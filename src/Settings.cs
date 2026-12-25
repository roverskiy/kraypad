using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace Kraypad
{
    public enum Act
    {
        None, Volume, Brightness, Tracks, Desktops,
        TaskView, Mute, Lock, PlayPause, ShowDesktop, Screenshot, Launch
    }

    /// <summary>Настройки лежат в settings.ini рядом с программой.</summary>
    public sealed class Settings
    {
        public static readonly Act[] EdgeActs = { Act.None, Act.Volume, Act.Brightness, Act.Tracks, Act.Desktops };
        public static readonly Act[] CornerActs = { Act.None, Act.TaskView, Act.Mute, Act.Lock, Act.PlayPause, Act.ShowDesktop, Act.Screenshot, Act.Launch };

        public readonly Dictionary<Zone, Act> Map = new Dictionary<Zone, Act>
        {
            { Zone.Left, Act.Brightness }, { Zone.Right, Act.Volume }, { Zone.Top, Act.Desktops }, { Zone.Bottom, Act.Tracks },
            { Zone.TopLeft, Act.TaskView }, { Zone.TopRight, Act.Mute }, { Zone.BottomLeft, Act.None }, { Zone.BottomRight, Act.Lock }
        };
        public bool Enabled = true;
        public int EdgeMm = 9;
        public int Sensitivity = 100; // проценты
        public string Command = "";
        public ThemeMode Theme = ThemeMode.System;
        public LookStyle Style = LookStyle.Fluent;
        public Clarity Clarity = Clarity.Low;
        public bool FirstRun;

        public void CopyFrom(Settings o)
        {
            foreach (var p in o.Map) Map[p.Key] = p.Value;
            Enabled = o.Enabled; EdgeMm = o.EdgeMm; Sensitivity = o.Sensitivity; Command = o.Command; Theme = o.Theme; Style = o.Style; Clarity = o.Clarity;
        }

        static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }
        static string FilePath { get { return Path.Combine(Path.GetDirectoryName(ExePath), "settings.ini"); } }

        public static bool IsEdge(Zone z) { return z >= Zone.Left && z <= Zone.Bottom; }

        public static string Title(Act a)
        {
            switch (a)
            {
                case Act.Volume: return "Громкость";
                case Act.Brightness: return "Яркость экрана";
                case Act.Tracks: return "Треки";
                case Act.Desktops: return "Рабочие столы";
                case Act.TaskView: return "Обзор окон";
                case Act.Mute: return "Без звука";
                case Act.Lock: return "Блокировка";
                case Act.PlayPause: return "Пауза";
                case Act.ShowDesktop: return "Свернуть всё";
                case Act.Screenshot: return "Снимок экрана";
                case Act.Launch: return "Своя программа";
                default: return "Ничего";
            }
        }

        /// <summary>Значок из шрифта Segoe Fluent Icons.</summary>
        public static string Glyph(Act a)
        {
            switch (a)
            {
                case Act.Volume: return "\uE995";
                case Act.Brightness: return "\uE706";
                case Act.Tracks: return "\uE893";
                case Act.Desktops: return "\uE737";
                case Act.TaskView: return "\uE7C4";
                case Act.Mute: return "\uE74F";
                case Act.Lock: return "\uE72E";
                case Act.PlayPause: return "\uE768";
                case Act.ShowDesktop: return "\uE8FC";
                case Act.Screenshot: return "\uE722";
                case Act.Launch: return "\uE7AC";
                default: return "\uE738";
            }
        }

        public static Settings Load()
        {
            var s = new Settings();
            bool known = false; // в файле от прежней версии прозрачности ещё нет
            if (!File.Exists(FilePath)) { s.FirstRun = true; return s; }
            try
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    int n; Zone z; Act a; ThemeMode m; LookStyle look; Clarity clear;
                    if (k == "Enabled") s.Enabled = v != "0";
                    else if (k == "EdgeMm" && int.TryParse(v, out n)) s.EdgeMm = Math.Max(3, Math.Min(15, n));
                    else if (k == "Sensitivity" && int.TryParse(v, out n)) s.Sensitivity = Math.Max(30, Math.Min(300, n));
                    else if (k == "Command") s.Command = v;
                    else if (k == "Style") { if (Enum.TryParse(v, out look)) s.Style = look; }
                    else if (k == "Clarity") { if (Enum.TryParse(v, out clear) && Enum.IsDefined(typeof(Clarity), clear)) { s.Clarity = clear; known = true; } }
                    else if (k == "Theme") { if (Enum.TryParse(v, out m)) s.Theme = m; }
                    else if (Enum.TryParse(k, out z) && s.Map.ContainsKey(z) && Enum.TryParse(v, out a)
                             && Array.IndexOf(IsEdge(z) ? EdgeActs : CornerActs, a) >= 0) s.Map[z] = a;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!known && s.Style == LookStyle.Glass) s.Clarity = Clarity.Medium; // ближе всего к прежнему виду стекла
            return s;
        }

        /// <returns>Текст ошибки или null.</returns>
        public string Save()
        {
            var l = new List<string>();
            l.Add("Enabled=" + (Enabled ? "1" : "0"));
            l.Add("EdgeMm=" + EdgeMm.ToString(CultureInfo.InvariantCulture));
            l.Add("Sensitivity=" + Sensitivity.ToString(CultureInfo.InvariantCulture));
            l.Add("Command=" + Command);
            l.Add("Theme=" + Theme);
            l.Add("Style=" + Style);
            l.Add("Clarity=" + Clarity);
            foreach (var p in Map) l.Add(p.Key + "=" + p.Value);
            try { File.WriteAllLines(FilePath, l.ToArray()); return null; }
            catch (IOException e) { return e.Message; }
            catch (UnauthorizedAccessException e) { return e.Message; }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool Autostart
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && string.Equals(k.GetValue("Kraypad") as string, RunValue, StringComparison.OrdinalIgnoreCase);
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue("Kraypad", RunValue); else k.DeleteValue("Kraypad", false);
            }
        }

        static string RunValue { get { return "\"" + ExePath + "\" --tray"; } }
    }
}
