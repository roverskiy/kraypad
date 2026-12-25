using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Kraypad
{
    /// <summary>Индикатор поверх окон в стиле Windows 11. Не забирает фокус и пропускает мышь.</summary>
    public sealed class Osd : Window
    {
        const double BarWidth = 150;
        const double Bleed = 16; // запас снимка, чтобы размытие не темнело по краям

        readonly TextBlock icon = new TextBlock(), label = new TextBlock(), number = new TextBlock();
        readonly Border fill = new Border(), plain = new Border(), shadow = new Border(), lens = new Border();
        readonly Grid bar = new Grid(), card = new Grid();
        readonly Image back = new Image { Stretch = Stretch.Fill };
        readonly TranslateTransform slide = new TranslateTransform();
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
        bool open;
        byte density;

        public Osd()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Title = "Kraypad";
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;

            icon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            icon.FontSize = 18;
            icon.Width = 24;
            icon.VerticalAlignment = VerticalAlignment.Center;
            label.FontSize = number.FontSize = 14;
            label.VerticalAlignment = number.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(10, 0, 4, 1);
            number.Width = 36;
            number.TextAlignment = TextAlignment.Right;
            number.Margin = new Thickness(0, 0, 0, 1);

            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Opacity = 0.55 };
            track.SetResourceReference(Border.BackgroundProperty, "StrokeStrong");
            fill.Height = 4;
            fill.CornerRadius = new CornerRadius(2);
            fill.HorizontalAlignment = HorizontalAlignment.Left;
            fill.Width = 0;
            fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            bar.Width = BarWidth;
            bar.Margin = new Thickness(12, 0, 0, 0);
            bar.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(track);
            bar.Children.Add(fill);

            row.Children.Add(icon); row.Children.Add(bar); row.Children.Add(number); row.Children.Add(label);
            foreach (TextBlock t in new[] { icon, label, number }) t.SetResourceReference(TextBlock.ForegroundProperty, "Text");

            row.Margin = new Thickness(17, 0, 17, 0);
            card.Height = 48;
            card.Margin = new Thickness(20, 12, 20, 28);
            card.RenderTransform = slide;
            card.Opacity = 0;

            // Тень отдельно: иначе под стеклом тень отбрасывал бы и текст.
            shadow.Background = Brushes.Black;
            shadow.Margin = new Thickness(1);
            shadow.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 5, Direction = 270, Opacity = 0.3 };
            plain.BorderThickness = new Thickness(1);
            plain.SetResourceReference(Border.BackgroundProperty, "Popup");
            plain.SetResourceReference(Border.BorderBrushProperty, "PopupStroke");
            // Стекло: размытый снимок экрана под индикатором, преломлённый шейдером.
            Canvas.SetLeft(back, -Bleed);
            Canvas.SetTop(back, -Bleed);
            back.Effect = new BlurEffect { Radius = 9 };
            var clip = new Canvas { ClipToBounds = true }; // Canvas: снимок не должен влиять на размер индикатора
            clip.Children.Add(back);
            lens.Child = clip;
            foreach (UIElement x in new UIElement[] { shadow, plain, lens, row }) card.Children.Add(x);
            Content = card;

            timer.Tick += delegate { Dismiss(); };
            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                // NOACTIVATE, TOOLWINDOW, TRANSPARENT, LAYERED
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80 | 0x20 | 0x80000);
            };
        }

        /// <param name="value">0..100 рисует шкалу, -1 показывает только текст.</param>
        public void Popup(string glyph, string text, int value)
        {
            bool scale = value >= 0;
            icon.Text = glyph;
            label.Text = text;
            bar.Visibility = number.Visibility = scale ? Visibility.Visible : Visibility.Collapsed;
            label.Visibility = scale ? Visibility.Collapsed : Visibility.Visible;
            if (scale)
            {
                number.Text = value.ToString();
                double w = BarWidth * value / 100;
                if (open) Animate(fill, WidthProperty, w, 90, null);
                else { fill.BeginAnimation(WidthProperty, null); fill.Width = w; }
            }

            row.InvalidateMeasure(); // иначе вернётся размер прошлого показа
            card.InvalidateMeasure();
            card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size size = card.DesiredSize; // вместе с полями под тень
            Rect a = SystemParameters.WorkArea;
            Left = Math.Round(a.Left + (a.Width - size.Width) / 2);
            Top = Math.Round(a.Bottom - size.Height + 12);
            Skin(size);
            if (!IsVisible) Show();
            if (!open)
            {
                open = true;
                if (card.Opacity < 0.05) slide.Y = 16;
                Animate(card, OpacityProperty, 1, 120, null);
                Animate(slide, TranslateTransform.YProperty, 0, 220, null);
            }
            timer.Stop();
            timer.Interval = TimeSpan.FromMilliseconds(scale ? 1100 : 1500);
            timer.Start();
        }

        /// <summary>Готовит фон: обычный или стеклянный.</summary>
        void Skin(Size size)
        {
            // В стиле Windows 11 индикатор просвечивает только на двух верхних ступенях.
            bool glass = GlassEffect.Supported && Theme.Clarity >= (Theme.Glass ? Clarity.Low : Clarity.Medium);
            double w = size.Width - card.Margin.Left - card.Margin.Right, h = card.Height;
            if (glass && !IsVisible)
            {
                // Снимаем экран, пока индикатор скрыт, чтобы он не попал в собственное отражение.
                DpiScale k = VisualTreeHelper.GetDpi(this);
                BitmapSource shot = ScreenShot.Take(
                    (int)((Left + card.Margin.Left - Bleed) * k.DpiScaleX), (int)((Top + card.Margin.Top - Bleed) * k.DpiScaleY),
                    (int)((w + 2 * Bleed) * k.DpiScaleX), (int)((h + 2 * Bleed) * k.DpiScaleY));
                back.Source = shot;
                if (shot != null) density = Density(ScreenShot.Brightness(shot));
            }
            back.Width = w + 2 * Bleed;
            back.Height = h + 2 * Bleed;
            glass &= back.Source != null;
            plain.Visibility = glass ? Visibility.Collapsed : Visibility.Visible;
            lens.Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
            plain.CornerRadius = shadow.CornerRadius = new CornerRadius(Theme.Glass ? h / 2 : 8);
            if (!glass) { lens.Effect = null; back.Source = null; return; }
            Color tint = Theme.Dark ? Color.FromRgb(0x14, 0x17, 0x1E) : Colors.White;
            tint.A = density;
            lens.Effect = Theme.Glass
                ? new GlassEffect { Size = new Size(w, h), Radius = h / 2, Bezel = 16, Strength = 30, Rim = 0.85, Tint = tint }
                : new GlassEffect { Size = new Size(w, h), Radius = 8, Bezel = 8, Strength = 0, Rim = 0.3, Tint = tint };
        }

        /// <summary>Плотность оттенка: по настройке, но не меньше нужной, чтобы текст читался над этим местом экрана.</summary>
        static byte Density(double under)
        {
            double want = Theme.Dark ? new[] { 1, 0.68, 0.5, 0.3 }[(int)Theme.Clarity] : new[] { 1, 0.78, 0.62, 0.4 }[(int)Theme.Clarity];
            if (!Theme.Glass) want += 0.15;
            const double darkMax = 104, lightMin = 150; // предельная яркость фона под белым и под чёрным текстом
            double need = Theme.Dark ? (under - darkMax) / Math.Max(1, under - 23) : (lightMin - under) / Math.Max(1, 255 - under);
            return (byte)(255 * Math.Min(1, Math.Max(want, need)));
        }
        /// <summary>Один раз выводит индикатор полностью прозрачным, чтобы первый настоящий показ не запаздывал.</summary>
        public void Warm()
        {
            if (open || IsVisible) return;
            Popup("\uE995", "", 0);
            open = false;
            timer.Stop();
            card.BeginAnimation(OpacityProperty, null);
            card.Opacity = 0;
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate { if (!open) { Hide(); back.Source = null; } });
        }
        public void Dismiss()
        {
            timer.Stop();
            if (!open) return;
            open = false;
            Animate(slide, TranslateTransform.YProperty, 10, 160, null);
            Animate(card, OpacityProperty, 0, 160, delegate { if (!open) { Hide(); back.Source = null; } });
        }

        static void Animate(IAnimatable o, DependencyProperty p, double to, int ms, EventHandler done)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            if (done != null) a.Completed += done;
            o.BeginAnimation(p, a);
        }

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    }
}
