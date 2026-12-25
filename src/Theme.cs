using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Kraypad
{
    public enum ThemeMode { System, Light, Dark }
    public enum LookStyle { Fluent, Glass }
    /// <summary>Прозрачность окна и индикатора: от сплошного фона до почти чистого акрила.</summary>
    public enum Clarity { Off, Low, Medium, High }

    /// <summary>Цвета Windows 11 для светлой и тёмной темы. Акцент берётся из настроек Windows.</summary>
    public static class Theme
    {
        public static bool Dark, Glass;
        public static Clarity Clarity;
        /// <summary>Вуаль между размытым экраном и содержимым. Самая тонкая подобрана так, чтобы текст читался и над белым, и над чёрным.</summary>
        public static Color Veil;
        public static Color GlassTint;
        public static double CardRadius { get { return Glass ? 22 : 8; } }
        public static event Action Changed;
        static Color applied;

        /// <summary>В Windows сменили тему или акцентный цвет, а у нас ещё старые.</summary>
        public static bool Outdated(ThemeMode mode)
        {
            bool dark = mode == ThemeMode.Dark || (mode == ThemeMode.System && SystemDark());
            return dark != Dark || Accent(dark) != applied;
        }

        public static void Apply(ThemeMode mode, LookStyle style, Clarity clarity)
        {
            Clarity = clarity;
            Glass = style == LookStyle.Glass;
            Dark = mode == ThemeMode.Dark || (mode == ThemeMode.System && SystemDark());
            Color accent = applied = Accent(Dark);
            ResourceDictionary r = Application.Current.Resources;
            Set(r, "Accent", accent);
            Set(r, "AccentHover", Color.FromArgb(0xE6, accent.R, accent.G, accent.B));
            Set(r, "AccentPressed", Color.FromArgb(0xCC, accent.R, accent.G, accent.B));
            Set(r, "OnAccent", Dark ? "#FF000000" : "#FFFFFFFF");
            Set(r, "Text", Dark ? "#FFFFFFFF" : "#E4000000");
            Set(r, "Text2", Dark ? "#C8FFFFFF" : "#9E000000");
            Set(r, "TextOff", Dark ? "#5DFFFFFF" : "#5C000000");
            Set(r, "CardFill", Dark ? "#0DFFFFFF" : "#B3FFFFFF");
            Set(r, "CardStroke", Dark ? "#1A000000" : "#0F000000");
            Set(r, "Fill", Dark ? "#0FFFFFFF" : "#C8FFFFFF");
            Set(r, "FillHover", Dark ? "#18FFFFFF" : "#80F6F6F6");
            Set(r, "FillPressed", Dark ? "#08FFFFFF" : "#4DF0F0F0");
            Set(r, "FillOff", Dark ? "#0BFFFFFF" : "#4DF9F9F9");
            Set(r, "Stroke", Dark ? "#18FFFFFF" : "#1C000000");
            Set(r, "StrokeStrong", Dark ? "#8BFFFFFF" : "#72000000");
            Set(r, "Subtle", Dark ? "#0FFFFFFF" : "#0A000000");
            Set(r, "SubtlePressed", Dark ? "#0AFFFFFF" : "#06000000");
            Set(r, "Popup", Dark ? "#FF2C2C2C" : "#FFF9F9F9");
            Set(r, "PopupStroke", Dark ? "#FF434343" : "#FFDADADA");
            Set(r, "Solid", Dark ? "#FF202020" : "#FFF3F3F3");
            Set(r, "Pad", Dark ? "#FF1B1B1D" : "#FFFFFFFF");
            Set(r, "PadStroke", Dark ? "#FF4A4A4E" : "#FFC9CBD0");
            Set(r, "Smoke", Dark ? "#66000000" : "#4D000000");
            int c = (int)clarity;
            byte[] veil = Glass ? (Dark ? new byte[] { 255, 0xA0, 0x68, 0x38 } : new byte[] { 255, 0xD0, 0xA8, 0x60 })
                                : (Dark ? new byte[] { 255, 0, 0x98, 0x50 } : new byte[] { 255, 0, 0xB0, 0x60 }); // Low: чистая Mica
            Color solid = Dark ? (Glass ? Hex("#FF16181F") : Hex("#FF202020")) : (Glass ? Hex("#FFECF0F7") : Hex("#FFF3F3F3"));
            Veil = Color.FromArgb(veil[c], solid.R, solid.G, solid.B);
            r["AccentStroke"] = Brushes.Transparent;
            Set(r, "AccentOff", Dark ? "#18FFFFFF" : "#1C000000");
            if (clarity >= Clarity.Medium)
            {
                // Над акрилом карточки темнее фона, а подписи ярче: иначе они теряются над светлым окном.
                if (Dark) Set(r, "CardFill", "#30000000");
                Set(r, "Text2", Dark ? "#DEFFFFFF" : "#B3000000");
            }
            if (Glass) ApplyGlass(r);
            r["RCard"] = new CornerRadius(CardRadius);
            r["RCtl"] = new CornerRadius(Glass ? 16 : 4);
            r["RItem"] = new CornerRadius(Glass ? 13 : 4);
            r["RPop"] = new CornerRadius(Glass ? 20 : 8);
            DarkMenus(Dark);
            if (Changed != null) Changed();
        }

        /// <summary>Поверх обычных цветов: прозрачные заливки, а кромки с бликом сверху.</summary>
        static void ApplyGlass(ResourceDictionary r)
        {
            int c = (int)Clarity;
            GlassTint = Dark ? Color.FromArgb(new byte[] { 0x5C, 0x66, 0x54, 0x3C }[c], 0x12, 0x15, 0x1C) : Color.FromArgb(new byte[] { 0x80, 0x90, 0x78, 0x58 }[c], 255, 255, 255);
            r["CardFill"] = r["CardStroke"] = Brushes.Transparent; // пластины рисует GlassLayer
            Set(r, "Fill", Dark ? "#1FFFFFFF" : "#99FFFFFF");
            Set(r, "FillHover", Dark ? "#33FFFFFF" : "#D9FFFFFF");
            Set(r, "FillPressed", Dark ? "#14FFFFFF" : "#66FFFFFF");
            Set(r, "FillOff", Dark ? "#12FFFFFF" : "#4DFFFFFF");
            Set(r, "Subtle", Dark ? "#1FFFFFFF" : "#12000000");
            Set(r, "Popup", Dark ? "#F5262A33" : "#F7FBFCFF");
            Set(r, "PopupStroke", Dark ? "#40FFFFFF" : "#26000000");
            Set(r, "Pad", Dark ? "#8010131A" : "#B3FFFFFF");
            Set(r, "PadStroke", Dark ? "#4DFFFFFF" : "#40000000");
            Set(r, "Text2", Dark ? "#D9FFFFFF" : "#B3000000");
            Set(r, "AccentOff", Dark ? "#1FFFFFFF" : "#14000000");
            r["Stroke"] = Dark ? Shine("#73FFFFFF", "#14FFFFFF", "#33FFFFFF") : Shine("#FFFFFFFF", "#1F000000", "#2E000000");
            r["AccentStroke"] = Shine("#B3FFFFFF", "#0DFFFFFF", "#40FFFFFF");
        }

        static Brush Shine(string top, string mid, string bottom)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            b.GradientStops.Add(new GradientStop(Hex(top), 0));
            b.GradientStops.Add(new GradientStop(Hex(mid), 0.5));
            b.GradientStops.Add(new GradientStop(Hex(bottom), 1));
            b.Freeze();
            return b;
        }

        static Color Hex(string s) { return (Color)ColorConverter.ConvertFromString(s); }

        static void Set(ResourceDictionary r, string key, string hex) { Set(r, key, Hex(hex)); }
        static void Set(ResourceDictionary r, string key, Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            r[key] = b;
        }

        public static SolidColorBrush Brush(string key) { return (SolidColorBrush)Application.Current.Resources[key]; }

        static bool SystemDark()
        {
            object v = Read(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme");
            return v is int && (int)v == 0;
        }

        static Color Accent(bool dark)
        {
            // Палитра Windows: от светлого оттенка к тёмному, по 4 байта. Те же оттенки берут стандартные приложения.
            var p = Read(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette") as byte[];
            int i = dark ? 4 : 16;
            if (p != null && p.Length >= 28) return Color.FromRgb(p[i], p[i + 1], p[i + 2]);
            return dark ? Color.FromRgb(0x4C, 0xC2, 0xFF) : Color.FromRgb(0x00, 0x67, 0xC0);
        }

        static object Read(string key, string name)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key)) return k == null ? null : k.GetValue(name);
        }

        /// <summary>Тёмный заголовок, скругления и фон Mica. На старых Windows остаётся сплошной фон.</summary>
        public static void Dress(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            // Без системного меню Windows не рисует свои кнопки поверх наших.
            SetWindowLong(h, -16, GetWindowLong(h, -16) & ~0x80000);
            int dark = Dark ? 1 : 0, round = 2, mica = Clarity == Clarity.Off ? 1 : Clarity == Clarity.Low && !Glass ? 2 : 3; // нет, Mica (цвет обоев), акрил (размытый экран)
            DwmSetWindowAttribute(h, 20, ref dark, 4);
            DwmSetWindowAttribute(h, 33, ref round, 4);
            bool ok = DwmSetWindowAttribute(h, 38, ref mica, 4) == 0;
            w.Background = !ok ? Brush("Solid") : new SolidColorBrush(Glass ? Colors.Transparent : Veil); // в стекле вуаль рисует GlassLayer
            HwndSource src = HwndSource.FromHwnd(h);
            if (src != null && src.CompositionTarget != null)
                src.CompositionTarget.BackgroundColor = ok ? Colors.Transparent : Brush("Solid").Color;
        }

        static void DarkMenus(bool dark)
        {
            try { SetPreferredAppMode(dark ? 2 : 3); FlushMenuThemes(); }
            catch (EntryPointNotFoundException) { } // старая Windows: меню останется светлым
        }

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
        [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();
    }
}
