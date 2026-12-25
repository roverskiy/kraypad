using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Kraypad
{
    /// <summary>Живая схема тачпада: зоны со значками действий, касания и след пальца.</summary>
    public sealed class PadView : FrameworkElement
    {
        struct Trace { public Point P; public int T; }

        const int TraceMs = 260;
        static readonly Typeface Icons = new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        static readonly Typeface Ui = new Typeface("Segoe UI Variable Text, Segoe UI");

        readonly Dictionary<Zone, double> glow = new Dictionary<Zone, double>();
        readonly List<Trace> trace = new List<Trace>();
        List<Contact> tips = new List<Contact>();
        Zone current, hover;
        bool running;

        public PadInfo Pad;
        public Settings Config;
        public double CornerMm = 13;

        public PadView()
        {
            foreach (Zone z in Enum.GetValues(typeof(Zone))) glow[z] = 0;
            Unloaded += delegate { Stop(); };
        }

        static double Round { get { return Theme.Glass ? 17 : 12; } }
        double W { get { return Pad == null ? 105 : Pad.WidthMm; } }
        double H { get { return Pad == null ? 65 : Pad.HeightMm; } }

        public void Touch(PadInfo pad, List<Contact> t, Zone z)
        {
            Pad = pad;
            tips = t;
            current = z;
            if (t.Count == 1) trace.Add(new Trace { P = new Point(t[0].X, t[0].Y), T = Environment.TickCount });
            Start();
        }

        /// <summary>Подсвечивает зону, список которой сейчас под мышью.</summary>
        public void Hover(Zone z) { hover = z; Start(); }

        public void Redraw() { InvalidateVisual(); }

        void Start()
        {
            InvalidateVisual();
            if (running) return;
            running = true;
            CompositionTarget.Rendering += Step;
        }

        void Stop()
        {
            if (!running) return;
            running = false;
            CompositionTarget.Rendering -= Step;
        }

        void Step(object s, EventArgs e)
        {
            bool busy = false;
            foreach (Zone z in new List<Zone>(glow.Keys))
            {
                double target = z == Zone.None ? 0 : z == current ? 1 : z == hover ? 0.45 : 0, v = glow[z];
                if (Math.Abs(target - v) < 0.01) { glow[z] = target; continue; }
                glow[z] = v + (target - v) * 0.22;
                busy = true;
            }
            int now = Environment.TickCount;
            trace.RemoveAll(delegate(Trace t) { return unchecked(now - t.T) > TraceMs; });
            InvalidateVisual();
            if (!busy && trace.Count == 0) Stop();
        }

        protected override void OnRender(DrawingContext g)
        {
            if (Config == null || ActualWidth < 10) return;
            double k = Math.Min((ActualWidth - 2) / W, (ActualHeight - 2) / H);
            double w = W * k, h = H * k, x0 = (ActualWidth - w) / 2, y0 = (ActualHeight - h) / 2;
            var body = new Rect(x0, y0, w, h);
            g.DrawRoundedRectangle(Theme.Brush("Pad"), new Pen(Theme.Brush("PadStroke"), 1), body, Round, Round);

            double e = Config.EdgeMm * k, c = CornerMm * k, gap = 3;
            double tl = On(Zone.TopLeft) ? c : 0, tr = On(Zone.TopRight) ? c : 0, bl = On(Zone.BottomLeft) ? c : 0, br = On(Zone.BottomRight) ? c : 0;
            // Если угол свободен, вертикальные края доходят до конца, а горизонтальные начинаются после них.
            double le = On(Zone.Left) ? e : 0, re = On(Zone.Right) ? e : 0;
            Area(g, Zone.Left, x0, y0 + tl, e, h - tl - bl, gap);
            Area(g, Zone.Right, x0 + w - e, y0 + tr, e, h - tr - br, gap);
            double l = Math.Max(tl, le), r = Math.Max(tr, re);
            Area(g, Zone.Top, x0 + l, y0, w - l - r, e, gap);
            l = Math.Max(bl, le); r = Math.Max(br, re);
            Area(g, Zone.Bottom, x0 + l, y0 + h - e, w - l - r, e, gap);
            Area(g, Zone.TopLeft, x0, y0, c, c, gap);
            Area(g, Zone.TopRight, x0 + w - c, y0, c, c, gap);
            Area(g, Zone.BottomLeft, x0, y0 + h - c, c, c, gap);
            Area(g, Zone.BottomRight, x0 + w - c, y0 + h - c, c, c, gap);

            g.PushClip(new RectangleGeometry(body, Round, Round));
            Color a = Theme.Brush("Accent").Color;
            int now = Environment.TickCount;
            for (int i = 1; i < trace.Count; i++)
            {
                double life = 1 - Math.Min(1, unchecked(now - trace[i].T) / (double)TraceMs);
                var pen = new Pen(Tint(a, life * 0.55), 14 * life) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                g.DrawLine(pen, At(trace[i - 1].P, x0, y0, k), At(trace[i].P, x0, y0, k));
            }
            foreach (Contact t in tips)
            {
                Point p = At(new Point(t.X, t.Y), x0, y0, k);
                Color col = t.Confident ? a : Theme.Brush("StrokeStrong").Color;
                g.DrawEllipse(Tint(col, 0.25), null, p, 17, 17);
                g.DrawEllipse(Tint(col, 1), new Pen(Theme.Brush("Pad"), 2), p, 9, 9);
            }
            g.Pop();

            if (tips.Count == 0 && trace.Count == 0)
            {
                FormattedText t = Text(Pad == null ? "Тачпад не найден" : "Коснитесь тачпада", Ui, 14, Theme.Brush("Text2"));
                g.DrawText(t, new Point(x0 + (w - t.Width) / 2, y0 + (h - t.Height) / 2));
            }
        }

        bool On(Zone z) { return Config.Map[z] != Act.None; }

        void Area(DrawingContext g, Zone z, double x, double y, double w, double h, double gap)
        {
            if (!On(z) || w <= 2 * gap || h <= 2 * gap) return;
            var r = new Rect(x + gap, y + gap, w - 2 * gap, h - 2 * gap);
            double v = glow[z];
            Color a = Theme.Brush("Accent").Color;
            g.DrawRoundedRectangle(Tint(a, 0.16 + 0.84 * v), null, r, Math.Min(Round - 5, Math.Min(r.Width, r.Height) / 2), Math.Min(Round - 5, Math.Min(r.Width, r.Height) / 2));
            double size = Math.Min(15, Math.Min(r.Width, r.Height) - 3);
            if (size < 8) return;
            FormattedText t = Text(Settings.Glyph(Config.Map[z]), Icons, size, v > 0.6 ? Theme.Brush("OnAccent") : Theme.Brush("Text"));
            g.DrawText(t, new Point(r.X + (r.Width - t.Width) / 2, r.Y + (r.Height - t.Height) / 2));
        }

        static Point At(Point mm, double x0, double y0, double k) { return new Point(x0 + mm.X * k, y0 + mm.Y * k); }

        static Brush Tint(Color c, double alpha)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(c.A * Math.Max(0, Math.Min(1, alpha))), c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        FormattedText Text(string s, Typeface f, double size, Brush b)
        {
            return new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f, size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
    }
}
