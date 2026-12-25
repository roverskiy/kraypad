using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace Kraypad
{
    /// <summary>Окно установки и удаления в стиле программы.</summary>
    public sealed class SetupWindow
    {
        readonly Window w;
        readonly FrameworkElement root;
        readonly Button go, second;
        readonly TextBlock head, info;
        readonly bool remove;
        bool busy;

        /// <summary>Общая точка входа. Возвращает код завершения.</summary>
        public static int Run(string[] args, bool remove)
        {
            bool quiet = Array.IndexOf(args, "--quiet") >= 0;
            if (remove && !Installer.RunningInstalled)
            {
                if (!quiet) MessageBox.Show("Эта копия Kraypad не установлена, её можно просто удалить вместе с папкой.", "Kraypad");
                return 1;
            }
            if (quiet)
            {
                if (remove) Installer.Uninstall();
                else
                {
                    Installer.Install(Array.IndexOf(args, "--no-autostart") < 0, Array.IndexOf(args, "--no-desktop") < 0);
                    Installer.Start("--tray");
                }
                return 0;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Theme.Apply(ThemeMode.System, LookStyle.Fluent, Clarity.Low);
            Window main = new SetupWindow(remove).w;
            main.Closed += delegate { app.Shutdown(); };
            app.Run(main);
            return 0;
        }

        SetupWindow(bool remove)
        {
            this.remove = remove;
            Assembly me = Assembly.GetExecutingAssembly();
            Window styles; // стили кнопок и переключателей общие с окном настроек
            using (Stream s = me.GetManifestResourceStream("SettingsWindow.xaml")) styles = (Window)XamlReader.Load(s);
            w = new Window
            {
                Title = remove ? "Удаление Kraypad" : "Установка Kraypad", Width = 440, Height = remove ? 340 : 580,
                ResizeMode = ResizeMode.CanMinimize, WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Resources = styles.Resources, FontFamily = styles.FontFamily, FontSize = 14, UseLayoutRounding = true
            };
            w.SetResourceReference(Control.ForegroundProperty, "Text");
            WindowChrome.SetWindowChrome(w, new WindowChrome { CaptionHeight = 44, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            using (Stream s = me.GetManifestResourceStream("SetupWindow.xaml")) root = (FrameworkElement)XamlReader.Load(s);
            w.Content = root;

            BitmapDecoder icon;
            using (Stream s = me.GetManifestResourceStream("app.ico")) icon = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            w.Icon = icon.Frames[0];
            Get<Image>("Logo").Source = SettingsWindow.Closest(icon.Frames[0], 20);
            Get<Image>("Big").Source = SettingsWindow.Closest(icon.Frames[0], 128);
            Get<TextBlock>("Caption").Text = w.Title;
            Get<TextBlock>("Credits").Text = Program.Credits;
            go = Get<Button>("Go"); second = Get<Button>("Second"); head = Get<TextBlock>("Head"); info = Get<TextBlock>("Info");
            Get<Button>("Close").Click += delegate { w.Close(); };
            w.SourceInitialized += delegate { Theme.Dress(w); };
            w.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) { e.Cancel = busy; };

            if (remove)
            {
                Options(false);
                Say("Удалить Kraypad?", "Программа, её настройки, ярлыки и автозапуск будут удалены.");
                Buttons("Удалить", delegate { Work(Installer.Uninstall); }, "Отмена", w.Close);
                return;
            }
            bool update = Installer.Installed || Installer.OldInstalled;
            if (update)
            {
                Get<CheckBox>("Auto").IsChecked = Installer.Autostart;
                Get<CheckBox>("Desktop").IsChecked = Installer.HasDesktopLink;
            }
            Say("Kraypad", "Громкость, яркость и быстрые действия на краях и углах тачпада.");
            if (new TouchpadReader().Detect() == null)
            {
                Get<TextBlock>("Warn").Text = "На этом компьютере не найден высокоточный тачпад (Precision Touchpad). Без него жесты работать не будут.";
                Get<TextBlock>("Warn").Visibility = Visibility.Visible;
            }
            Buttons(update ? "Обновить" : "Установить", delegate
            {
                bool auto = Get<CheckBox>("Auto").IsChecked == true, desk = Get<CheckBox>("Desktop").IsChecked == true;
                Work(delegate { Installer.Install(auto, desk); Installer.Start("--tray"); });
            }, null, null);
        }

        T Get<T>(string name) where T : class { return (T)root.FindName(name); }

        void Say(string title, string text) { head.Text = title; info.Text = text; }
        void Options(bool on)
        {
            foreach (string n in new[] { "Options", "Smart" }) Get<FrameworkElement>(n).Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        Action onGo, onSecond;
        bool wired;
        void Buttons(string a, Action doA, string b, Action doB)
        {
            go.Content = a; onGo = doA;
            second.Content = b; onSecond = doB;
            second.Visibility = b == null ? Visibility.Collapsed : Visibility.Visible;
            if (wired) return;
            wired = true;
            go.Click += delegate { onGo(); };
            second.Click += delegate { onSecond(); };
        }

        void Work(Action job)
        {
            busy = true;
            go.IsEnabled = second.IsEnabled = root.IsEnabled = false;
            go.Content = remove ? "Удаляю…" : "Устанавливаю…";
            var t = new Thread(delegate()
            {
                string error = null;
                try { job(); }
                catch (Exception e) { error = e.Message; }
                w.Dispatcher.BeginInvoke((Action)delegate { Done(error); });
            });
            t.SetApartmentState(ApartmentState.STA); // ярлыки создаёт COM
            t.Start();
        }

        void Done(string error)
        {
            busy = false;
            go.IsEnabled = second.IsEnabled = root.IsEnabled = true;
            if (error != null)
            {
                Say("Не получилось", error);
                go.Content = "Повторить";
                return;
            }
            Options(false);
            Get<FrameworkElement>("Warn").Visibility = Visibility.Collapsed;
            if (remove)
            {
                Say("Kraypad удалён", "Спасибо, что пользовались.");
                Buttons("Закрыть", w.Close, null, null);
                return;
            }
            Say("Готово", "Kraypad уже работает, его значок в области уведомлений рядом с часами.\n\nПроведите пальцем вверх или вниз по правому краю тачпада: изменится громкость. По левому краю: яркость.");
            Buttons("Открыть настройки", delegate { Installer.Start(""); w.Close(); }, "Закрыть", w.Close);
        }
    }
}
