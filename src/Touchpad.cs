using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Kraypad
{
    /// <summary>Одно касание. Координаты в миллиметрах от левого верхнего угла тачпада.</summary>
    public struct Contact
    {
        public int Id;
        public double X, Y;
        public bool Confident; // false: прошивка считает касание ладонью
    }

    public sealed class PadInfo
    {
        public double WidthMm, HeightMm;
        public bool RealSize; // false: тачпад не сообщил размер, взят типовой
        public int Fingers;
    }

    /// <summary>Разбирает отчёты Precision Touchpad из Raw Input и собирает из них кадры.</summary>
    public sealed class TouchpadReader
    {
        const int HidpSuccess = 0x00110000;
        const ushort PageGeneric = 0x01, PageButton = 0x09, PageDigitizer = 0x0D;

        sealed class Axis { public int Min, Max; public double Mm; }
        sealed class Finger { public ushort Link; public Axis X, Y; }
        sealed class Device
        {
            public IntPtr Preparsed;
            public List<Finger> Fingers = new List<Finger>();
            public PadInfo Info;
            public int Expected;
            public bool Button;
            public List<Contact> Tips = new List<Contact>();
        }

        readonly Dictionary<IntPtr, Device> devices = new Dictionary<IntPtr, Device>();

        /// <summary>Кадр целиком: касающиеся пальцы и состояние физической кнопки.</summary>
        public event Action<PadInfo, List<Contact>, bool> Frame;

        public static bool Register(IntPtr hwnd)
        {
            var rid = new RAWINPUTDEVICE[1];
            rid[0].UsagePage = PageDigitizer;
            rid[0].Usage = 0x05;
            rid[0].Flags = 0x00000100; // RIDEV_INPUTSINK: получать ввод и в фоне
            rid[0].Target = hwnd;
            return RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        }

        /// <summary>Ищет подключённый тачпад, не дожидаясь касания.</summary>
        public PadInfo Detect()
        {
            uint count = 0, size = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
            GetRawInputDeviceList(null, ref count, size);
            if (count == 0) return null;
            var list = new RAWINPUTDEVICELIST[count];
            uint got = GetRawInputDeviceList(list, ref count, size);
            if (got == uint.MaxValue) return null;
            for (int i = 0; i < got; i++)
            {
                if (list[i].Type != 2) continue;
                Device d = GetDevice(list[i].Device);
                if (d != null) return d.Info;
            }
            return null;
        }

        public void Process(IntPtr rawInput)
        {
            int header = 8 + 2 * IntPtr.Size;
            uint size = 0;
            GetRawInputData(rawInput, 0x10000003, IntPtr.Zero, ref size, (uint)header);
            if (size == 0) return;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetRawInputData(rawInput, 0x10000003, buf, ref size, (uint)header) != size) return;
                if (Marshal.ReadInt32(buf) != 2) return; // RIM_TYPEHID
                Device d = GetDevice(Marshal.ReadIntPtr(buf, 8));
                if (d == null) return;
                int len = Marshal.ReadInt32(buf, header), n = Marshal.ReadInt32(buf, header + 4);
                for (int i = 0; i < n; i++)
                    Report(d, IntPtr.Add(buf, header + 8 + i * len), (uint)len);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        void Report(Device d, IntPtr rep, uint len)
        {
            uint count;
            if (HidP_GetUsageValue(0, PageDigitizer, 0, 0x54, out count, d.Preparsed, rep, len) != HidpSuccess) return;

            // Если пальцев больше, чем мест в отчёте, кадр приходит частями,
            // и число касаний указано только в первой из них.
            if (count > 0 || d.Expected <= 0)
            {
                d.Expected = (int)count;
                d.Tips.Clear();
            }
            d.Button = HasUsage(d, PageButton, 0, 1, rep, len);

            foreach (Finger f in d.Fingers)
            {
                if (d.Expected <= 0) break;
                d.Expected--;
                bool tip, conf;
                Switches(d, f.Link, rep, len, out tip, out conf);
                if (!tip) continue;
                uint id, x, y;
                if (HidP_GetUsageValue(0, PageDigitizer, f.Link, 0x51, out id, d.Preparsed, rep, len) != HidpSuccess) continue;
                if (HidP_GetUsageValue(0, PageGeneric, f.Link, 0x30, out x, d.Preparsed, rep, len) != HidpSuccess) continue;
                if (HidP_GetUsageValue(0, PageGeneric, f.Link, 0x31, out y, d.Preparsed, rep, len) != HidpSuccess) continue;
                var c = new Contact();
                c.Id = (int)id;
                c.X = Scale(f.X, x, d.Info.WidthMm);
                c.Y = Scale(f.Y, y, d.Info.HeightMm);
                c.Confident = conf;
                d.Tips.Add(c);
            }
            if (d.Expected > 0) return;
            if (Frame != null) Frame(d.Info, new List<Contact>(d.Tips), d.Button);
        }

        static double Scale(Axis a, uint v, double mm)
        {
            return ((int)v - a.Min) * mm / (a.Max - a.Min);
        }

        readonly ushort[] usages = new ushort[32];

        bool HasUsage(Device d, ushort page, ushort link, ushort usage, IntPtr rep, uint len)
        {
            uint n = (uint)usages.Length;
            if (HidP_GetUsages(0, page, link, usages, ref n, d.Preparsed, rep, len) != HidpSuccess) return false;
            for (int i = 0; i < n; i++) if (usages[i] == usage) return true;
            return false;
        }

        void Switches(Device d, ushort link, IntPtr rep, uint len, out bool tip, out bool conf)
        {
            tip = conf = false;
            uint n = (uint)usages.Length;
            if (HidP_GetUsages(0, PageDigitizer, link, usages, ref n, d.Preparsed, rep, len) != HidpSuccess) return;
            for (int i = 0; i < n; i++)
            {
                if (usages[i] == 0x42) tip = true;
                if (usages[i] == 0x47) conf = true;
            }
        }

        Device GetDevice(IntPtr handle)
        {
            Device d;
            if (devices.TryGetValue(handle, out d)) return d;
            d = Open(handle);
            devices[handle] = d;
            return d;
        }

        public void Forget() // после переподключения устройств
        {
            foreach (Device d in devices.Values) if (d != null) Marshal.FreeHGlobal(d.Preparsed);
            devices.Clear();
        }

        static Device Open(IntPtr handle)
        {
            uint size = 0;
            GetRawInputDeviceInfo(handle, 0x20000005, IntPtr.Zero, ref size); // RIDI_PREPARSEDDATA
            if (size == 0) return null;
            var d = new Device();
            d.Preparsed = Marshal.AllocHGlobal((int)size);
            if (GetRawInputDeviceInfo(handle, 0x20000005, d.Preparsed, ref size) != uint.MaxValue && Describe(d)) return d;
            Marshal.FreeHGlobal(d.Preparsed);
            return null;
        }

        static bool Describe(Device d)
        {
            var caps = new ushort[32];
            if (HidP_GetCaps(d.Preparsed, caps) != HidpSuccess) return false;
            if (caps[1] != PageDigitizer || caps[0] != 0x05) return false;
            ushort n = caps[24];
            if (n == 0) return false;
            var vals = new HIDP_VALUE_CAPS[n];
            if (HidP_GetValueCaps(0, vals, ref n, d.Preparsed) != HidpSuccess) return false;

            var byLink = new SortedDictionary<ushort, Finger>();
            for (int i = 0; i < n; i++)
            {
                if (vals[i].UsagePage != PageGeneric || (vals[i].Usage != 0x30 && vals[i].Usage != 0x31)) continue;
                if (vals[i].LogicalMax <= vals[i].LogicalMin) continue;
                Finger f;
                if (!byLink.TryGetValue(vals[i].LinkCollection, out f))
                {
                    f = new Finger();
                    f.Link = vals[i].LinkCollection;
                    byLink[f.Link] = f;
                }
                var a = new Axis();
                a.Min = vals[i].LogicalMin;
                a.Max = vals[i].LogicalMax;
                a.Mm = Millimetres(vals[i]);
                if (vals[i].Usage == 0x30) f.X = a; else f.Y = a;
            }
            foreach (Finger f in byLink.Values) if (f.X != null && f.Y != null) d.Fingers.Add(f);
            if (d.Fingers.Count == 0) return false;

            Finger first = d.Fingers[0];
            var info = new PadInfo();
            info.Fingers = d.Fingers.Count;
            info.RealSize = first.X.Mm > 30 && first.X.Mm < 300 && first.Y.Mm > 20 && first.Y.Mm < 200;
            info.WidthMm = info.RealSize ? first.X.Mm : 105;
            info.HeightMm = info.RealSize ? first.Y.Mm : 65;
            d.Info = info;
            return true;
        }

        static double Millimetres(HIDP_VALUE_CAPS v)
        {
            double unit;
            if (v.Units == 0x11) unit = 10;        // сантиметры
            else if (v.Units == 0x13) unit = 25.4; // дюймы
            else return 0;
            int exp = (int)(v.UnitsExp & 0xF);
            if (exp > 7) exp -= 16;
            return (v.PhysicalMax - v.PhysicalMin) * Math.Pow(10, exp) * unit;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

        [StructLayout(LayoutKind.Sequential)]
        struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }

        [StructLayout(LayoutKind.Explicit, Size = 72)]
        struct HIDP_VALUE_CAPS
        {
            [FieldOffset(0)] public ushort UsagePage;
            [FieldOffset(6)] public ushort LinkCollection;
            [FieldOffset(32)] public uint UnitsExp;
            [FieldOffset(36)] public uint Units;
            [FieldOffset(40)] public int LogicalMin;
            [FieldOffset(44)] public int LogicalMax;
            [FieldOffset(48)] public int PhysicalMin;
            [FieldOffset(52)] public int PhysicalMax;
            [FieldOffset(56)] public ushort Usage;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputDeviceList([In, Out] RAWINPUTDEVICELIST[] list, ref uint n, uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputData(IntPtr raw, uint cmd, IntPtr data, ref uint size, uint header);
        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
        static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, IntPtr data, ref uint size);
        [DllImport("hid.dll")]
        static extern int HidP_GetCaps(IntPtr pre, [Out] ushort[] caps);
        [DllImport("hid.dll")]
        static extern int HidP_GetValueCaps(int type, [Out] HIDP_VALUE_CAPS[] caps, ref ushort n, IntPtr pre);
        [DllImport("hid.dll")]
        static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint val, IntPtr pre, IntPtr rep, uint len);
        [DllImport("hid.dll")]
        static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] list, ref uint n, IntPtr pre, IntPtr rep, uint len);
    }
}
