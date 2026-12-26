using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Kraypad")]
[assembly: System.Reflection.AssemblyProduct("Kraypad")]
[assembly: System.Reflection.AssemblyCompany("Roverskiy")]
[assembly: System.Reflection.AssemblyCopyright("by Roverskiy, сделано вместе с Claude")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]

namespace Kraypad
{
    static class Program
    {
        /// <summary>Подпись с версией и авторами для окон.</summary>
        public static string Credits
        {
            get { return "Kraypad " + Assembly.GetExecutingAssembly().GetName().Version.ToString(2) + "  ·  by Roverskiy  ·  сделано вместе с Claude"; }
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (Array.IndexOf(args, "--uninstall") >= 0) return SetupWindow.Run(args, true);
            uint show = RegisterWindowMessage("Kraypad.ShowSettings");
            bool first;
            using (var mutex = new Mutex(true, "Local\\Kraypad.Single", out first))
            {
                if (!first) { PostMessage((IntPtr)0xFFFF, show, IntPtr.Zero, IntPtr.Zero); return 0; }
                var wpf = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                var app = new App(show, Array.IndexOf(args, "--tray") >= 0);
                wpf.Run();
                app.Close();
            }
            return 0;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    }

    /// <summary>Связывает тачпад, распознавание жестов, действия и интерфейс.</summary>
    sealed class App : IGestureHost
    {
        const double PercentPerMm = 1.7;   // весь край около 60 мм даёт полный диапазон
        const double StepMm = 12;          // длина свайпа для переключения трека или стола
        const int SilenceMs = 1000;
        const int ForeignMs = 80;          // Volume2 мигает нулём на частых изменениях: шлём их реже

        sealed class InputWindow : NativeWindow
        {
            public Action<Message> OnMessage;
            public InputWindow() { CreateHandle(new CreateParams { Caption = "Kraypad.Input" }); }
            protected override void WndProc(ref Message m)
            {
                if (OnMessage != null) OnMessage(m); // первые сообщения приходят ещё из CreateHandle
                base.WndProc(ref m);
            }
        }

        readonly Settings cfg = Settings.Load();
        readonly TouchpadReader reader = new TouchpadReader();
        readonly GestureEngine engine;
        readonly CursorGuard guard;
        readonly Brightness brightness;
        readonly InputWindow window;
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly Osd osd;
        const int FlyoutTicks = 4; // по 30 мс
        readonly System.Windows.Threading.DispatcherTimer keysTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        int keysTicks, keysValue;
        const int KeyStep = 2; // как в Windows
        readonly bool[] taken = new bool[3];
        bool locked;
        // В Volume2 индикатор для её клавиш и для внешних изменений включается отдельно, поэтому следим порознь.
        readonly ForeignOsd foreign = new ForeignOsd(), foreignKeys = new ForeignOsd();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly MenuItem enabledItem;
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
        readonly uint showMessage;
        SettingsWindow form;
        PadInfo pad;
        bool processing, stepDone, brightnessActive;
        double steps;
        int lastFrame, volumeNow, ticks;
        int volumeAt = Environment.TickCount - 60000, swipeAt = Environment.TickCount - 60000;
        ForeignOsd waiting; // ждём, появится ли индикатор Volume2

        public App(uint showMessage, bool quiet)
        {
            this.showMessage = showMessage;
            Theme.Apply(cfg.Theme, cfg.Style, cfg.Clarity);
            osd = new Osd();
            keysTimer.Tick += OnKeysTick;
            // Windows сменила тему или акцентный цвет: перекрашиваемся на ходу.
            SystemEvents.UserPreferenceChanged += OnPreference;
            engine = new GestureEngine(this);
            engine.EdgeMm = cfg.EdgeMm;
            guard = new CursorGuard(Drain);
            brightness = new Brightness(delegate(int v)
            {
                ui.BeginInvoke((Action)delegate { ShowBrightness(v); });
            });
            reader.Frame += OnFrame;

            window = new InputWindow { OnMessage = OnMessage };
            pad = reader.Detect();
            bool registered = TouchpadReader.Register(window.Handle);

            enabledItem = new MenuItem("Жесты включены", delegate { cfg.Enabled = !cfg.Enabled; Changed(); if (form != null) form.SyncEnabled(); });
            var settingsItem = new MenuItem("Настройки", delegate { ShowSettings(); }) { DefaultItem = true };
            tray.ContextMenu = new ContextMenu(new[] { enabledItem, settingsItem, new MenuItem("-"), new MenuItem("Выход", delegate { System.Windows.Application.Current.Shutdown(); }) });
            tray.DoubleClick += delegate { ShowSettings(); };
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) tray.Icon = new Icon(s, SystemInformation.SmallIconSize);
            tray.Visible = true;
            UpdateTray();

            timer.Tick += delegate
            {
                if (engine.Busy && unchecked(Environment.TickCount - lastFrame) > SilenceMs) engine.Pause();
                guard.Tick();
                Volume.Flush();
                if (waiting != null)
                {
                    waiting.Update();
                    if (!waiting.Active) ShowVolume(waiting, volumeNow);
                    else if (unchecked(Environment.TickCount - volumeAt) > 900) waiting = null;
                }
                if (ticks % 20 == 0) TakeKeys();
                if (ticks++ % 20 == 0) Volume.Watch(delegate(int v, bool m) { ui.BeginInvoke((Action)delegate { OnVolume(v, m); }); });
            };
            timer.Start();
            TakeKeys();
            SystemEvents.SessionSwitch += OnSession;
            ui.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)osd.Warm);

            if (pad == null || !registered)
                tray.ShowBalloonTip(5000, "Kraypad", "Не найден высокоточный тачпад (Precision Touchpad). Жесты работать не будут.", ToolTipIcon.Warning);
            if (cfg.FirstRun) cfg.Save();
            if (!quiet) ShowSettings();
        }

        // ---- ввод ----

        void OnMessage(Message m)
        {
            if (m.Msg == 0x00FF) Input(m.LParam);
            else if (m.Msg == 0x0219) { if (!processing) reader.Forget(); } // подключили или отключили устройство
            else if (m.Msg == 0x0312) VolumeKey((int)m.WParam);
            else if ((uint)m.Msg == showMessage) ShowSettings();
            else if ((uint)m.Msg == Installer.QuitMessage && (int)m.WParam == System.Diagnostics.Process.GetCurrentProcess().Id)
                System.Windows.Application.Current.Shutdown(); // просит установщик
        }

        // ---- клавиши громкости ----

        /// <summary>
        /// Забирает у Windows клавиши громкости, чтобы она не показывала свой индикатор.
        /// Если клавишу уже заняла другая программа, пробуем снова по таймеру, а пока всё работает по-старому.
        /// </summary>
        void TakeKeys()
        {
            if (locked) return;
            for (int i = 0; i < taken.Length; i++)
                if (!taken[i]) taken[i] = RegisterHotKey(window.Handle, i, 0, 0xAD + i); // без звука, тише, громче
        }

        void ReturnKeys()
        {
            for (int i = 0; i < taken.Length; i++)
                if (taken[i]) { UnregisterHotKey(window.Handle, i); taken[i] = false; }
        }

        /// <summary>На экране блокировки клавиши должны достаться самой Windows.</summary>
        void OnSession(object s, SessionSwitchEventArgs e)
        {
            if (e.Reason != SessionSwitchReason.SessionLock && e.Reason != SessionSwitchReason.SessionUnlock) return;
            bool on = e.Reason == SessionSwitchReason.SessionLock;
            ui.BeginInvoke((Action)delegate { locked = on; if (on) ReturnKeys(); else TakeKeys(); });
        }

        void VolumeKey(int key)
        {
            if (key == 0) { Run(Act.Mute); return; }
            if (!Volume.Begin()) { osd.Popup("\uE74F", "Нет устройства вывода", -1); return; }
            int now = Environment.TickCount;
            if (unchecked(now - volumeAt) > 1500) foreign.Begin();
            swipeAt = now;
            int v = Volume.Move(key == 2 ? KeyStep : -KeyStep);
            Volume.Flush();
            if (v >= 0) ShowVolume(foreign, Volume.Muted ? 0 : v);
        }

        void Input(IntPtr raw)
        {
            processing = true;
            try { reader.Process(raw); }
            finally { processing = false; }
        }

        /// <summary>Забирает касания из очереди до того, как решать судьбу щелчка.</summary>
        void Drain()
        {
            if (processing) return;
            MSG m;
            while (PeekMessage(out m, window.Handle, 0xFF, 0xFF, 1))
            {
                Input(m.LParam);
                DefWindowProc(m.Hwnd, m.Message, m.WParam, m.LParam);
            }
        }

        void OnFrame(PadInfo info, List<Contact> tips, bool button)
        {
            pad = info;
            lastFrame = Environment.TickCount;
            if (cfg.Enabled) engine.Frame(info, tips, button, lastFrame);
            if (form != null && form.Window.IsVisible) form.Touch(info, tips, engine.Current, engine.Note);
        }

        // ---- жесты ----

        public bool IsAssigned(Zone z) { return cfg.Map[z] != Act.None; }
        public void HoldCursor(bool hold, bool gesture) { guard.Hold(hold, gesture); }
        public void ShieldScroll() { guard.Shield(); }
        public void SuppressTapClick(bool on) { guard.SuppressClick(on); }

        public void EdgeBegin(Zone e)
        {
            steps = 0; stepDone = false;
            Act a = cfg.Map[e];
            if (a == Act.Volume)
            {
                if (!Volume.Begin()) osd.Popup("\uE74F", "Нет устройства вывода", -1);
                volumeAt = Environment.TickCount;
                foreign.Begin();
            }
            if (a == Act.Brightness) { brightnessActive = true; brightness.Begin(); }
        }

        public void EdgeMove(Zone e, double mm)
        {
            double percent = mm * PercentPerMm * cfg.Sensitivity / 100;
            switch (cfg.Map[e])
            {
                case Act.Volume:
                    Volume.MinMs = foreign.Active ? ForeignMs : 0;
                    int v = Volume.Move(percent);
                    swipeAt = Environment.TickCount;
                    if (v >= 0) ShowVolume(foreign, v);
                    break;
                case Act.Brightness:
                    brightness.Move(percent);
                    break;
                case Act.Tracks:
                case Act.Desktops:
                    steps += mm * cfg.Sensitivity / 100;
                    if (stepDone || Math.Abs(steps) < StepMm) break;
                    stepDone = true; // один свайп: одно переключение
                    bool next = steps > 0, tracks = cfg.Map[e] == Act.Tracks;
                    Later(delegate
                    {
                        if (tracks)
                        {
                            Sys.Keys(next ? (byte)0xB0 : (byte)0xB1);
                            osd.Popup(next ? "\uE893" : "\uE892", next ? "Следующий трек" : "Предыдущий трек", -1);
                        }
                        else Sys.Keys(0x11, 0x5B, next ? (byte)0x27 : (byte)0x25);
                    });
                    break;
            }
        }

        public void EdgeEnd(Zone e) { if (cfg.Map[e] == Act.Volume) Volume.Flush(); }

        /// <summary>Показывает громкость, если её не показывает Volume2.</summary>
        void ShowVolume(ForeignOsd f, int v)
        {
            volumeAt = Environment.TickCount;
            volumeNow = v;
            f.Update();
            if (f.Active) { waiting = f; osd.Dismiss(); return; }
            if (WindowsFlyout.Visible) { osd.Dismiss(); return; }
            waiting = null;
            osd.Popup(v == 0 ? "\uE74F" : v < 34 ? "\uE993" : v < 67 ? "\uE994" : "\uE995", "", v);
        }

        /// <summary>Громкость изменили не свайпом: клавишами или в другой программе.</summary>
        void OnVolume(int v, bool muted)
        {
            int now = Environment.TickCount;
            if (unchecked(now - swipeAt) < 300) return;
            if (unchecked(now - volumeAt) > 1500 || !foreignKeys.Present) foreignKeys.Begin();
            // Без Volume2 клавиши показывает сама Windows, второй индикатор не нужен.
            if (!foreignKeys.Present) return;
            // Volume2 прячет индикатор Windows не всегда. Он появляется чуть позже, поэтому сначала немного ждём.
            keysValue = muted ? 0 : v;
            if (keysTimer.IsEnabled && keysTicks < FlyoutTicks) return;
            keysTicks = osd.IsVisible ? FlyoutTicks - 1 : 0;
            keysTimer.Start();
        }

        void OnKeysTick(object s, EventArgs e)
        {
            keysTicks++;
            if (WindowsFlyout.Visible) { keysTimer.Stop(); osd.Dismiss(); return; }
            if (keysTicks == FlyoutTicks) ShowVolume(foreignKeys, keysValue);
            if (keysTicks > FlyoutTicks * 4) keysTimer.Stop(); // запоздавший индикатор Windows тоже учитываем
        }

        void ShowBrightness(int v)
        {
            if (!brightnessActive) return;
            if (v < 0) { brightnessActive = false; osd.Popup("\uE706", "Экран не поддерживает", -1); }
            else osd.Popup("\uE706", "", v);
        }

        public void CornerDoubleTap(Zone c)
        {
            Act a = cfg.Map[c];
            Later(delegate { Run(a); });
        }

        void Run(Act a)
        {
            switch (a)
            {
                case Act.TaskView: Sys.Keys(0x5B, 0x09); break;
                case Act.ShowDesktop: Sys.Keys(0x5B, 0x44); break;
                case Act.Screenshot: Sys.Keys(0x5B, 0x10, 0x53); break;
                case Act.Lock: Sys.Lock(); break;
                case Act.PlayPause: Sys.Keys(0xB3); osd.Popup("\uE768", "Пуск / пауза", -1); break;
                case Act.Mute:
                    int m = Volume.ToggleMute();
                    swipeAt = Environment.TickCount; // показываем сами, уведомление о громкости пропускаем
                    foreign.Begin();
                    if (m >= 0 && foreign.Active) break;
                    osd.Popup(m == 0 ? "\uE995" : "\uE74F", m < 0 ? "Нет устройства вывода" : m == 1 ? "Звук выключен" : "Звук включён", -1);
                    break;
                case Act.Launch:
                    if (!Sys.Launch(cfg.Command)) osd.Popup("\uE783", "Не удалось запустить", -1);
                    break;
            }
        }

        /// <summary>Выполняет действие после разбора касания, чтобы не задерживать мышь.</summary>
        void Later(Action a) { ui.BeginInvoke(a); }

        // ---- интерфейс ----

        void Changed()
        {
            engine.EdgeMm = cfg.EdgeMm;
            if (!cfg.Enabled) { engine.Abort(); guard.Release(); }
            UpdateTray();
            string err = cfg.Save();
            if (err != null) tray.ShowBalloonTip(5000, "Kraypad", "Настройки не сохранены: " + err, ToolTipIcon.Warning);
        }

        void UpdateTray()
        {
            enabledItem.Checked = cfg.Enabled;
            tray.Text = cfg.Enabled ? "Kraypad" : "Kraypad: жесты выключены";
        }

        void ShowSettings()
        {
            if (form == null) form = new SettingsWindow(cfg, pad, engine.CornerMm, LoadIcon(), Changed);
            form.Show();
        }

        static BitmapFrame LoadIcon()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
            {
                BitmapDecoder d = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                return d.Frames[0]; // Windows сама возьмёт из набора нужный размер
            }
        }

        void OnPreference(object s, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color) return;
            ui.BeginInvoke((Action)delegate
            {
                // Windows шлёт это событие по многу раз и по любому поводу
                if (!Theme.Outdated(cfg.Theme)) return;
                if (form != null) form.Restyle(); else Theme.Apply(cfg.Theme, cfg.Style, cfg.Clarity);
            });
        }

        public void Close()
        {
            SystemEvents.UserPreferenceChanged -= OnPreference;
            SystemEvents.SessionSwitch -= OnSession;
            ReturnKeys();
            timer.Stop();
            guard.Release();
            tray.Visible = false;
            tray.Dispose();
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MSG { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }
        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mod, int vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    }
}
