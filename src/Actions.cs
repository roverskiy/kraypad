using System;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

namespace Kraypad
{
    public static class Volume
    {
        static Guid ctx = Guid.Empty;

        static IAudioEndpointVolume Open()
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice dev;
            en.GetDefaultAudioEndpoint(0, 1, out dev); // вывод, мультимедиа
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object o;
            dev.Activate(ref iid, 23, IntPtr.Zero, out o);
            return (IAudioEndpointVolume)o;
        }

        static IAudioEndpointVolume current;
        static double level;
        static int sent, sentAt;
        static bool muted;
        /// <summary>Звук выключен. Обновляется в Begin и Move.</summary>
        public static bool Muted { get { return muted; } }

        /// <summary>Самый короткий промежуток между изменениями, мс.</summary>
        public static int MinMs;

        /// <summary>Берёт устройство вывода заново: его могли сменить между жестами.</summary>
        public static bool Begin()
        {
            try
            {
                current = Open();
                float v;
                current.GetMasterVolumeLevelScalar(out v);
                level = v * 100;
                sent = (int)Math.Round(level);
                current.GetMute(out muted);
                return true;
            }
            catch (Exception) { current = null; return false; }
        }

        public static int Move(double percent)
        {
            if (current == null) return -1;
            try
            {
                level = Math.Max(0, Math.Min(100, level + percent));
                if (muted && percent > 0) { current.SetMute(false, ref ctx); muted = false; }
                Send(false);
                return (int)Math.Round(level);
            }
            catch (Exception) { current = null; return -1; }
        }

        /// <summary>Досылает последнее значение, если его придержал MinMs.</summary>
        public static void Flush()
        {
            if (current == null) return;
            try { Send(true); }
            catch (Exception) { current = null; }
        }

        // Целыми процентами: каждое изменение получают все программы, которые следят за громкостью.
        static void Send(bool now)
        {
            int v = (int)Math.Round(level);
            if (v == sent || (!now && unchecked(Environment.TickCount - sentAt) < MinMs)) return;
            current.SetMasterVolumeLevelScalar(v / 100f, ref ctx);
            sent = v;
            sentAt = Environment.TickCount;
        }

        /// <summary>1: звук выключен, 0: включён, -1: нет устройства вывода.</summary>
        public static int ToggleMute()
        {
            try
            {
                IAudioEndpointVolume v = Open();
                bool m;
                v.GetMute(out m);
                v.SetMute(!m, ref ctx);
                return m ? 0 : 1;
            }
            catch (Exception) { return -1; }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            void OpenPropertyStore(int access, out IntPtr store);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolumeCallback { void OnNotify(IntPtr data); }

        sealed class Callback : IAudioEndpointVolumeCallback
        {
            public Action<int, bool> Changed;
            public void OnNotify(IntPtr data) // GUID (16 байт), BOOL muted, float громкость
            {
                float v = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(data, 20)), 0);
                Changed((int)Math.Round(v * 100), Marshal.ReadInt32(data, 16) != 0);
            }
        }

        static Callback callback;
        static IAudioEndpointVolume watched;
        static string watchedId;

        /// <summary>Подписка на громкость текущего устройства вывода. Повторный вызов замечает смену устройства.</summary>
        /// <param name="changed">Громкость и признак «без звука». Вызывается из чужого потока.</param>
        public static void Watch(Action<int, bool> changed)
        {
            try
            {
                IMMDevice dev;
                ((IMMDeviceEnumerator)new MMDeviceEnumerator()).GetDefaultAudioEndpoint(0, 1, out dev);
                string id;
                dev.GetId(out id);
                if (id == watchedId) return;
                if (callback == null) callback = new Callback { Changed = changed };
                if (watched != null) try { watched.UnregisterControlChangeNotify(callback); } catch (Exception) { }
                watched = null;
                watchedId = null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                dev.Activate(ref iid, 23, IntPtr.Zero, out o);
                var v = (IAudioEndpointVolume)o;
                v.RegisterControlChangeNotify(callback);
                watched = v;
                watchedId = id;
            }
            catch (Exception) { } // нет устройства вывода: попробуем в следующий раз
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            void RegisterControlChangeNotify(IAudioEndpointVolumeCallback p);
            void UnregisterControlChangeNotify(IAudioEndpointVolumeCallback p);
            void GetChannelCount(out uint n);
            void SetMasterVolumeLevel(float db, ref Guid ctx);
            void SetMasterVolumeLevelScalar(float v, ref Guid ctx);
            void GetMasterVolumeLevel(out float db);
            void GetMasterVolumeLevelScalar(out float v);
            void SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            void SetChannelVolumeLevelScalar(uint ch, float v, ref Guid ctx);
            void GetChannelVolumeLevel(uint ch, out float db);
            void GetChannelVolumeLevelScalar(uint ch, out float v);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
    }

    /// <summary>Яркость встроенного экрана. WMI медленный, поэтому работает в своём потоке.</summary>
    public sealed class Brightness
    {
        readonly object sync = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Action<int> changed;
        double pending;
        bool begin;

        /// <param name="changed">Новое значение в процентах, -1 при ошибке. Вызывается из рабочего потока.</param>
        public Brightness(Action<int> changed)
        {
            this.changed = changed;
            var t = new Thread(Loop);
            t.IsBackground = true;
            t.Start();
        }

        public void Begin() { lock (sync) { begin = true; pending = 0; } wake.Set(); }
        public void Move(double percent) { lock (sync) pending += percent; wake.Set(); }

        void Loop()
        {
            double level = -1;
            int sent = -1;
            while (true)
            {
                wake.WaitOne();
                bool first; double d;
                lock (sync) { first = begin; begin = false; d = pending; pending = 0; }
                try
                {
                    if (first) { level = -1; level = sent = Read(); }
                    if (level < 0) { if (first) changed(-1); continue; }
                    level = Math.Max(0, Math.Min(100, level + d));
                    int v = (int)Math.Round(level);
                    if (v != sent) { Write(v); sent = v; }
                    changed(v);
                }
                catch (Exception) { level = -1; changed(-1); }
            }
        }

        static int Read()
        {
            using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
            using (var r = s.Get())
                foreach (ManagementObject o in r) using (o) return Convert.ToInt32(o["CurrentBrightness"]);
            return -1;
        }

        static void Write(int v)
        {
            using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
            using (var r = s.Get())
                foreach (ManagementObject o in r) using (o) o.InvokeMethod("WmiSetBrightness", new object[] { 0u, (byte)v });
        }
    }

    public static class Sys
    {
        public static void Keys(params byte[] vk)
        {
            for (int i = 0; i < vk.Length; i++) keybd_event(vk[i], 0, Ext(vk[i]), UIntPtr.Zero);
            for (int i = vk.Length - 1; i >= 0; i--) keybd_event(vk[i], 0, Ext(vk[i]) | 2, UIntPtr.Zero);
        }

        static uint Ext(byte vk) // Win, стрелки влево и вправо, медиаклавиши
        {
            return vk == 0x5B || vk == 0x25 || vk == 0x27 || (vk >= 0xAD && vk <= 0xB3) ? 1u : 0u;
        }

        public static void Lock() { LockWorkStation(); }

        public static bool Launch(string target)
        {
            if (string.IsNullOrWhiteSpace(target)) return false;
            try { Process.Start(new ProcessStartInfo(target.Trim().Trim('"')) { UseShellExecute = true }); return true; }
            catch (Exception) { return false; }
        }

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern bool LockWorkStation();
    }
}
