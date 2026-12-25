using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Kraypad
{
    /// <summary>
    /// Следит за индикатором громкости программы Volume2, чтобы на экране не было двух сразу.
    /// Решает по факту: появился ли он после изменения громкости.
    /// </summary>
    public sealed class ForeignOsd
    {
        const int WaitMs = 450; // Volume2 показывает индикатор примерно через 0,2 с

        public static string ClassPrefix = "Volume2OSDWindow";

        IntPtr window;
        bool silent;    // окно есть, но индикатор не показывается: в Volume2 он выключен
        bool seen;
        int since;

        /// <summary>Чужой индикатор есть, свой показывать не надо.</summary>
        public bool Active { get { return window != IntPtr.Zero && !silent; } }

        /// <summary>Volume2 запущена.</summary>
        public bool Present { get { return window != IntPtr.Zero; } }

        public void Begin()
        {
            IntPtr w = Find();
            if (w != window) silent = true; // пока чужой индикатор не замечен, показываем свой
            window = w;
            seen = false;
            since = 0;
        }

        /// <summary>Вызывать после каждого изменения громкости.</summary>
        public void Update()
        {
            if (window == IntPtr.Zero) return;
            int now = Environment.TickCount;
            if (since == 0) since = now == 0 ? 1 : now;
            if (IsWindowVisible(window)) { seen = true; silent = false; }
            else if (!seen && unchecked(now - since) > WaitMs) silent = true;
        }

        static IntPtr Find()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                var name = new StringBuilder(128);
                GetClassName(h, name, name.Capacity);
                if (!name.ToString().StartsWith(ClassPrefix, StringComparison.Ordinal)) return true;
                RECT r;
                if (!GetWindowRect(h, out r) || r.R <= r.L) return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    }

    /// <summary>
    /// Собственный индикатор громкости Windows. В перечисление окон он не попадает,
    /// поэтому смотрим, какое окно лежит в точке, где он появляется: внизу по центру.
    /// </summary>
    public static class WindowsFlyout
    {
        public static bool Visible
        {
            get
            {
                RECT a;
                if (!SystemParametersInfo(0x30, 0, out a, 0)) return false; // рабочая область
                int h = a.B - a.T;
                IntPtr w = GetAncestor(WindowFromPoint(new POINT { X = (a.L + a.R) / 2, Y = a.B - h / 22 }), 2);
                var name = new StringBuilder(64);
                GetClassName(w, name, name.Capacity);
                RECT r;
                // Такой же класс у переключателя окон, но он во весь экран.
                return name.ToString() == "XamlExplorerHostIslandWindow" && GetWindowRect(w, out r) && r.B - r.T < h / 4;
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int p, out RECT r, int f);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, int flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    }
}
