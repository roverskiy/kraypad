using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Kraypad
{
    /// <summary>Строка списка действий.</summary>
    public sealed class ActItem
    {
        public Act Act { get; set; }
        public string Title { get { return Settings.Title(Act); } }
        public string Glyph { get { return Settings.Glyph(Act); } }
        public override string ToString() { return Title; } // так строку читает экранный диктор
    }

    /// <summary>
    /// Окно настроек. Разметка лежит в SettingsWindow.xaml, правки копятся в черновике
    /// и начинают действовать по кнопке «Применить». Тема меняется сразу.
    /// </summary>
    public sealed class SettingsWindow
    {
        const double BaseWidth = 880, BaseHeight = 742, LaunchHeight = 60;

        public readonly Window Window;
        readonly Settings cfg, draft = new Settings();
        readonly Action changed;
        readonly PadView view;
        readonly Dictionary<Zone, ComboBox> combos = new Dictionary<Zone, ComboBox>();
        readonly CheckBox enabled, auto;
        readonly Slider edge, sens;
        readonly TextBox command;
        readonly TextBlock note, dirty, credits;
        readonly Button apply;
        readonly FrameworkElement launchRow, ask;
        readonly Grid root;
        readonly GlassLayer glass;
        readonly Image fade = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        bool loading = true;
        int restyle;

        public SettingsWindow(Settings cfg, PadInfo pad, double cornerMm, BitmapFrame icon, Action changed)
        {
            this.cfg = cfg;
            this.changed = changed;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("SettingsWindow.xaml"))
                Window = (Window)XamlReader.Load(s);
            Window.Icon = icon;
            Get<Image>("Logo").Source = Closest(icon, 16 * VisualTreeHelper.GetDpi(Window).DpiScaleX);

            root = Get<Grid>("Root");
            var cards = new List<FrameworkElement>();
            for (int i = 1; i <= 7; i++) cards.Add(Get<Border>("Card" + i));
            glass = new GlassLayer(cards);
            foreach (FrameworkElement x in new FrameworkElement[] { glass, fade }) Grid.SetRowSpan(x, 3);
            root.Children.Insert(0, glass);
            root.Children.Add(fade);
            glass.Refresh();

            enabled = Get<CheckBox>("Enabled");
            auto = Get<CheckBox>("Auto");
            edge = Get<Slider>("Edge");
            sens = Get<Slider>("Sens");
            command = Get<TextBox>("Command");
            note = Get<TextBlock>("Note");
            dirty = Get<TextBlock>("Dirty");
            credits = Get<TextBlock>("Credits");
            credits.Text = Program.Credits;
            apply = Get<Button>("Apply");
            launchRow = Get<FrameworkElement>("LaunchRow");
            ask = Get<FrameworkElement>("Ask");
            view = new PadView { Pad = pad, Config = draft, CornerMm = cornerMm };
            Get<Border>("PadHost").Child = view;

            foreach (Zone zone in new List<Zone>(draft.Map.Keys))
            {
                Zone z = zone;
                ComboBox c = Get<ComboBox>(z.ToString());
                foreach (Act a in Settings.IsEdge(z) ? Settings.EdgeActs : Settings.CornerActs) c.Items.Add(new ActItem { Act = a });
                c.SelectionChanged += delegate { if (loading) return; draft.Map[z] = ((ActItem)c.SelectedItem).Act; Edited(); };
                c.MouseEnter += delegate { view.Hover(z); };
                c.MouseLeave += delegate { view.Hover(Zone.None); };
                combos[z] = c;
            }
            enabled.Click += delegate { draft.Enabled = enabled.IsChecked == true; Edited(); };
            auto.Click += delegate { Edited(); };
            edge.ValueChanged += delegate { ShowNumbers(); if (loading) return; draft.EdgeMm = (int)edge.Value; Edited(); };
            sens.ValueChanged += delegate { ShowNumbers(); if (loading) return; draft.Sensitivity = (int)sens.Value; Edited(); };
            command.TextChanged += delegate { if (loading) return; draft.Command = command.Text; Edited(); };
            LookButton("ThemeSystem", cfg.Theme == ThemeMode.System, delegate { cfg.Theme = ThemeMode.System; });
            LookButton("ThemeLight", cfg.Theme == ThemeMode.Light, delegate { cfg.Theme = ThemeMode.Light; });
            LookButton("ThemeDark", cfg.Theme == ThemeMode.Dark, delegate { cfg.Theme = ThemeMode.Dark; });
            LookButton("StyleFluent", cfg.Style == LookStyle.Fluent, delegate { cfg.Style = LookStyle.Fluent; });
            LookButton("StyleGlass", cfg.Style == LookStyle.Glass, delegate { cfg.Style = LookStyle.Glass; });
            foreach (Clarity x in Enum.GetValues(typeof(Clarity)))
            {
                Clarity c = x;
                LookButton("Clarity" + c, cfg.Clarity == c, delegate { cfg.Clarity = c; });
            }

            Get<Button>("Browse").Click += delegate
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = "Программы|*.exe;*.lnk;*.bat|Все файлы|*.*" };
                if (d.ShowDialog(Window) == true) command.Text = d.FileName;
            };
            Get<Button>("Defaults").Click += delegate
            {
                // Программа, тема, стиль, автозапуск и общий выключатель остаются как были.
                draft.CopyFrom(new Settings { Enabled = draft.Enabled, Command = draft.Command, Theme = draft.Theme, Style = draft.Style, Clarity = draft.Clarity });
                Fill(auto.IsChecked == true);
                Edited();
            };
            apply.Click += delegate { ApplyDraft(); };
            Get<Button>("Min").Click += delegate { Window.WindowState = WindowState.Minimized; };
            Get<Button>("Close").Click += delegate { Window.Close(); };
            Get<Button>("AskYes").Click += delegate { ApplyDraft(); Dismiss(); };
            Get<Button>("AskNo").Click += delegate { Reset(); Dismiss(); };
            Get<Button>("AskCancel").Click += delegate { ask.Visibility = Visibility.Collapsed; };

            Window.SourceInitialized += delegate { Theme.Dress(Window); };
            Theme.Changed += delegate { Theme.Dress(Window); glass.Refresh(); view.Redraw(); };
            Window.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Escape || ask.Visibility != Visibility.Visible) return;
                ask.Visibility = Visibility.Collapsed;
                e.Handled = true;
            };
            Window.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                e.Cancel = true; // окно прячется, приложение живёт в трее
                if (!apply.IsEnabled) { Window.Hide(); return; }
                ask.Visibility = Visibility.Visible;
                Get<Button>("AskYes").Focus();
            };
            Reset();
        }

        T Get<T>(string name) where T : class
        {
            var x = Window.FindName(name) as T;
            if (x == null) throw new InvalidOperationException("В разметке нет элемента " + name);
            return x;
        }

        /// <summary>Кнопка темы или стиля: действует сразу, без «Применить».</summary>
        void LookButton(string name, bool on, Action set)
        {
            var b = Get<RadioButton>(name);
            b.IsChecked = on;
            b.Checked += delegate
            {
                set();
                draft.Theme = cfg.Theme;
                draft.Style = cfg.Style;
                draft.Clarity = cfg.Clarity;
                Restyle();
                changed();
            };
        }

        /// <summary>
        /// Меняет тему так, что старый вид плавно растворяется в новом. Фон окна Windows меняет мгновенно,
        /// не дожидаясь содержимого, поэтому снимок старого вида должен оказаться на экране раньше.
        /// </summary>
        public void Restyle()
        {
            int id = ++restyle; // новый щелчок отменяет незаконченную смену
            BitmapSource shot = null;
            if (Window.IsVisible && Window.WindowState != WindowState.Minimized && SystemParameters.ClientAreaAnimation)
            {
                Point a = root.PointToScreen(new Point(0, 0)), b = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
                shot = ScreenShot.Take((int)Math.Round(a.X), (int)Math.Round(a.Y), (int)Math.Round(b.X - a.X), (int)Math.Round(b.Y - a.Y));
            }
            fade.BeginAnimation(UIElement.OpacityProperty, null);
            fade.Source = shot;
            fade.Visibility = shot == null ? Visibility.Collapsed : Visibility.Visible;
            if (shot == null) { Theme.Apply(cfg.Theme, cfg.Style, cfg.Clarity); return; }

            AfterFrames(3, id, delegate
            {
                Theme.Apply(cfg.Theme, cfg.Style, cfg.Clarity);
                AfterFrames(4, id, delegate
                {
                    var o = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                    o.Completed += delegate
                    {
                        if (id != restyle) return;
                        fade.Visibility = Visibility.Collapsed;
                        fade.Source = null;
                    };
                    fade.BeginAnimation(UIElement.OpacityProperty, o);
                });
            });
        }

        /// <summary>Ждёт, пока на экран выйдет заданное число кадров.</summary>
        void AfterFrames(int count, int id, Action then)
        {
            TimeSpan last = TimeSpan.MinValue;
            EventHandler tick = null;
            tick = delegate(object s, EventArgs e)
            {
                TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
                if (now == last) return; // за один кадр событие может прийти дважды
                last = now;
                if (id == restyle && count-- > 0) return;
                CompositionTarget.Rendering -= tick;
                if (id == restyle) then();
            };
            CompositionTarget.Rendering += tick;
        }
        public static BitmapFrame Closest(BitmapFrame icon, double px)
        {
            BitmapFrame best = icon;
            foreach (BitmapFrame f in icon.Decoder.Frames)
                if (Math.Abs(f.PixelWidth - px) < Math.Abs(best.PixelWidth - px)) best = f;
            return best;
        }
        public void Show()
        {
            Window.Show();
            if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
            Window.Activate();
        }

        /// <summary>Жесты включили или выключили из меню в трее.</summary>
        public void SyncEnabled() { draft.Enabled = cfg.Enabled; enabled.IsChecked = cfg.Enabled; }

        public void Touch(PadInfo pad, List<Contact> t, Zone z, string text)
        {
            view.Touch(pad, t, z);
            if (text.Length > 0 && note.Text != text) note.Text = text;
        }

        void Reset()
        {
            draft.CopyFrom(cfg);
            Fill(Settings.Autostart);
            SetDirty(false);
        }

        void Fill(bool autostart)
        {
            loading = true;
            enabled.IsChecked = draft.Enabled;
            auto.IsChecked = autostart;
            foreach (var p in combos)
                foreach (ActItem i in p.Value.Items) if (i.Act == draft.Map[p.Key]) p.Value.SelectedItem = i;
            edge.Value = draft.EdgeMm;
            sens.Value = draft.Sensitivity;
            command.Text = draft.Command;
            loading = false;
            ShowNumbers();
            Sync();
        }

        void ShowNumbers()
        {
            Get<TextBlock>("EdgeText").Text = (int)edge.Value + " мм";
            Get<TextBlock>("SensText").Text = (int)sens.Value + "%";
        }

        void Edited() { SetDirty(true); Sync(); }

        void SetDirty(bool on)
        {
            apply.IsEnabled = on;
            dirty.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            credits.Visibility = on ? Visibility.Collapsed : Visibility.Visible; // место одно на двоих
        }

        void Sync()
        {
            bool launch = draft.Map.ContainsValue(Act.Launch);
            launchRow.Visibility = launch ? Visibility.Visible : Visibility.Collapsed;
            // На небольших экранах и при крупном масштабе окно целиком уменьшается, чтобы кнопки не ушли за край.
            double height = BaseHeight + (launch ? LaunchHeight : 0);
            Rect area = SystemParameters.WorkArea;
            double k = Math.Min(1, Math.Min((area.Height - 16) / height, (area.Width - 16) / BaseWidth));
            root.LayoutTransform = k < 1 ? new ScaleTransform(k, k) : null;
            Window.Width = Math.Floor(BaseWidth * k);
            Window.Height = Math.Floor(height * k);
            if (Window.IsVisible && Window.Top + Window.Height > area.Bottom) Window.Top = Math.Max(area.Top, area.Bottom - Window.Height - 8);
            // Смена высоты окна прерывает пересчёт разметки, поэтому запускаем его заново до самого верха.
            for (DependencyObject o = launchRow; o != null; o = VisualTreeHelper.GetParent(o))
                if (o is UIElement) ((UIElement)o).InvalidateMeasure();
            view.Redraw();
        }

        void ApplyDraft()
        {
            cfg.CopyFrom(draft);
            changed();
            SetDirty(false);
            try { if (Settings.Autostart != (auto.IsChecked == true)) Settings.Autostart = auto.IsChecked == true; }
            catch (Exception ex) { note.Text = "Не удалось изменить автозапуск: " + ex.Message; }
        }

        void Dismiss() { ask.Visibility = Visibility.Collapsed; Window.Hide(); }
    }
}
