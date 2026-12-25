using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Kraypad
{
    /// <summary>Шейдер из Glass.hlsl: преломление фона у кромки, оттенок и блик.</summary>
    public sealed class GlassEffect : ShaderEffect
    {
        static readonly PixelShader shader = Load();

        static PixelShader Load()
        {
            var p = new PixelShader { ShaderRenderMode = ShaderRenderMode.HardwareOnly };
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Glass.ps")) p.SetStreamSource(s);
            p.Freeze();
            return p;
        }

        /// <summary>Видеокарта тянет шейдер. Иначе стекло рисуется простой полупрозрачной заливкой.</summary>
        public static bool Supported { get { return RenderCapability.Tier >> 16 >= 1 && RenderCapability.IsPixelShaderVersionSupported(3, 0); } }

        public static readonly DependencyProperty BackProperty = RegisterPixelShaderSamplerProperty("Back", typeof(GlassEffect), 0);
        public static readonly DependencyProperty SizeProperty = Reg("Size", typeof(Size), new Size(100, 100), 0);
        public static readonly DependencyProperty RadiusProperty = Reg("Radius", typeof(double), 18.0, 1);
        public static readonly DependencyProperty BezelProperty = Reg("Bezel", typeof(double), 18.0, 2);
        public static readonly DependencyProperty StrengthProperty = Reg("Strength", typeof(double), 26.0, 3);
        public static readonly DependencyProperty TintProperty = Reg("Tint", typeof(Color), Colors.Transparent, 4);
        public static readonly DependencyProperty RimProperty = Reg("Rim", typeof(double), 0.7, 5);

        static DependencyProperty Reg(string name, Type t, object def, int register)
        {
            return DependencyProperty.Register(name, t, typeof(GlassEffect), new UIPropertyMetadata(def, PixelShaderConstantCallback(register)));
        }

        public GlassEffect()
        {
            PixelShader = shader;
            foreach (DependencyProperty p in new[] { BackProperty, SizeProperty, RadiusProperty, BezelProperty, StrengthProperty, TintProperty, RimProperty })
                UpdateShaderValue(p);
        }

        public Size Size { set { SetValue(SizeProperty, value); } }
        public double Radius { set { SetValue(RadiusProperty, value); } }
        public double Bezel { set { SetValue(BezelProperty, value); } }
        public double Strength { set { SetValue(StrengthProperty, value); } }
        public Color Tint { set { SetValue(TintProperty, value); } }
        public double Rim { set { SetValue(RimProperty, value); } }
    }

    /// <summary>
    /// Слой под содержимым окна: мягкие цветные пятна и по стеклянной пластине на месте каждой карточки.
    /// Пластины преломляют пятна, поэтому кромки выглядят объёмными.
    /// </summary>
    public sealed class GlassLayer : Grid
    {
        readonly Canvas ambient = new Canvas(), plates = new Canvas();
        readonly List<FrameworkElement> targets = new List<FrameworkElement>();
        readonly List<Rectangle> rects = new List<Rectangle>();
        readonly Ellipse[] orbs = new Ellipse[4];

        public GlassLayer(IEnumerable<FrameworkElement> cards)
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
            for (int i = 0; i < orbs.Length; i++) ambient.Children.Add(orbs[i] = new Ellipse());
            Children.Add(ambient);
            Children.Add(plates);
            foreach (FrameworkElement c in cards)
            {
                targets.Add(c);
                var r = new Rectangle();
                rects.Add(r);
                plates.Children.Add(r);
            }
            SizeChanged += delegate { PlaceOrbs(); };
            LayoutUpdated += delegate { if (IsVisible) PlacePlates(); };
        }

        /// <summary>Вызывать после смены темы или стиля.</summary>
        public void Refresh()
        {
            Visibility = Theme.Glass ? Visibility.Visible : Visibility.Collapsed;
            if (!Theme.Glass) return;
            Color a = Theme.Brush("Accent").Color;
            ambient.Background = new SolidColorBrush(Theme.Veil);
            double k = Theme.Dark ? 0.62 : 0.5;
            Paint(orbs[0], a, k);
            Paint(orbs[1], Shift(a, 48), k * 0.9);
            Paint(orbs[2], Shift(a, -38), k * 0.8);
            Paint(orbs[3], Shift(a, 105), k * 0.55);
            PlaceOrbs();
            foreach (Rectangle r in rects)
            {
                if (!GlassEffect.Supported)
                {
                    r.Effect = null;
                    r.RadiusX = r.RadiusY = Theme.CardRadius;
                    r.Fill = new SolidColorBrush(Theme.GlassTint);
                    continue;
                }
                r.Effect = new GlassEffect { Radius = Theme.CardRadius, Bezel = 20, Strength = 34, Tint = Theme.GlassTint, Rim = Theme.Dark ? 0.62 : 0.95 };
                r.Fill = new VisualBrush(ambient) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
                r.Tag = null; // заставит пересчитать положение
            }
            InvalidateArrange();
        }

        void PlaceOrbs()
        {
            double w = ActualWidth, h = ActualHeight;
            Put(orbs[0], w * 0.08, h * 0.10, w * 0.62);
            Put(orbs[1], w * 0.95, h * 0.30, w * 0.60);
            Put(orbs[2], w * 0.22, h * 0.98, w * 0.64);
            Put(orbs[3], w * 0.80, h * 1.00, w * 0.46);
        }

        static void Put(Ellipse e, double x, double y, double d)
        {
            e.Width = e.Height = d;
            Canvas.SetLeft(e, x - d / 2);
            Canvas.SetTop(e, y - d / 2);
        }

        void PlacePlates()
        {
            for (int i = 0; i < rects.Count; i++)
            {
                FrameworkElement c = targets[i];
                Rectangle r = rects[i];
                if (!c.IsVisible || c.ActualWidth < 1 || !c.IsDescendantOf((Visual)Parent)) { r.Visibility = Visibility.Collapsed; continue; }
                r.Visibility = Visibility.Visible;
                Point p = c.TranslatePoint(new Point(0, 0), this);
                var box = new Rect(p, new Size(c.ActualWidth, c.ActualHeight));
                if (r.Tag is Rect && (Rect)r.Tag == box) continue;
                r.Tag = box;
                r.Width = box.Width; r.Height = box.Height;
                Canvas.SetLeft(r, box.X); Canvas.SetTop(r, box.Y);
                var b = r.Fill as VisualBrush;
                if (b != null) b.Viewbox = box;
                var e = r.Effect as GlassEffect;
                if (e != null) e.Size = box.Size;
            }
        }

        static void Paint(Ellipse e, Color c, double alpha)
        {
            var g = new RadialGradientBrush();
            // Плавный спад без видимой границы пятна
            foreach (double t in new[] { 0, 0.2, 0.4, 0.6, 0.8, 1.0 })
                g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * alpha * Math.Pow(1 - t, 1.6)), c.R, c.G, c.B), t));
            g.Freeze();
            e.Fill = g;
        }

        /// <summary>Поворачивает оттенок: пятна остаются роднёй акцентного цвета Windows.</summary>
        static Color Shift(Color c, double deg)
        {
            double a = deg * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
            double r = c.R, g = c.G, b = c.B;
            return Color.FromRgb(
                Clamp((0.213 + cos * 0.787 - sin * 0.213) * r + (0.715 - cos * 0.715 - sin * 0.715) * g + (0.072 - cos * 0.072 + sin * 0.928) * b),
                Clamp((0.213 - cos * 0.213 + sin * 0.143) * r + (0.715 + cos * 0.285 + sin * 0.140) * g + (0.072 - cos * 0.072 - sin * 0.283) * b),
                Clamp((0.213 - cos * 0.213 - sin * 0.787) * r + (0.715 - cos * 0.715 + sin * 0.715) * g + (0.072 + cos * 0.928 + sin * 0.072) * b));
        }

        static byte Clamp(double v) { return (byte)Math.Max(0, Math.Min(255, v)); }
    }

    public static class ScreenShot
    {
        /// <summary>Снимок куска экрана в физических пикселях. Нужен индикатору, чтобы преломлять то, что под ним.</summary>
        public static BitmapSource Take(int x, int y, int w, int h)
        {
            try
            {
                using (var b = new System.Drawing.Bitmap(w, h))
                {
                    using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(x, y, 0, 0, b.Size);
                    IntPtr bmp = b.GetHbitmap();
                    try
                    {
                        BitmapSource s = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        s.Freeze();
                        return s;
                    }
                    finally { DeleteObject(bmp); }
                }
            }
            catch (System.ComponentModel.Win32Exception) { return null; } // экран заблокирован
        }

        /// <summary>Средняя яркость снимка, 0..255.</summary>
        public static double Brightness(BitmapSource s)
        {
            int stride = s.PixelWidth * 4;
            var px = new byte[stride * s.PixelHeight];
            new FormatConvertedBitmap(s, PixelFormats.Bgr32, null, 0).CopyPixels(px, stride, 0);
            double sum = 0;
            for (int i = 0; i < px.Length; i += 4) sum += px[i] * 0.07 + px[i + 1] * 0.72 + px[i + 2] * 0.21;
            return sum / (px.Length / 4);
        }

        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    }
}
