using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace Kraypad
{
    /// <summary>Установка для текущего пользователя, без прав администратора, и удаление.</summary>
    public static class Installer
    {
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Kraypad";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Payload = "payload.exe";

        public static readonly string Dir = Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), @"Programs\Kraypad");
        public static readonly string Exe = Path.Combine(Dir, "Kraypad.exe");
        static readonly string StartLink = Path.Combine(Folder(Environment.SpecialFolder.Programs), "Kraypad.lnk");
        static readonly string DesktopLink = Path.Combine(Folder(Environment.SpecialFolder.DesktopDirectory), "Kraypad.lnk");

        // Прежнее имя программы: установка переносит оттуда настройки и убирает старую копию.
        const string OldName = "EdgePad";
        const string OldUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + OldName;
        static readonly string OldDir = Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), @"Programs\" + OldName);
        static readonly string OldExe = Path.Combine(OldDir, OldName + ".exe");
        static readonly string OldStartLink = Path.Combine(Folder(Environment.SpecialFolder.Programs), OldName + ".lnk");
        static readonly string OldDesktopLink = Path.Combine(Folder(Environment.SpecialFolder.DesktopDirectory), OldName + ".lnk");

        static string Folder(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }

        public static bool Installed { get { return File.Exists(Exe); } }
        public static bool HasDesktopLink { get { return File.Exists(DesktopLink) || !Installed && OldInstalled && File.Exists(OldDesktopLink); } }

        /// <summary>Стоит ли наша программа под прежним именем. Одноимённую чужую не трогаем: сверяем автора и папку.</summary>
        public static bool OldInstalled
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(OldUninstallKey))
                    return k != null && File.Exists(OldExe) && k.GetValue("Publisher") as string == "Roverskiy" && Same(k.GetValue("InstallLocation") as string, OldDir);
            }
        }

        /// <summary>Автозапуск установленной копии.</summary>
        public static bool Autostart
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && (Same(k.GetValue("Kraypad") as string, RunValue) || !Installed && OldInstalled && Same(k.GetValue(OldName) as string, OldRunValue));
            }
        }

        static string RunValue { get { return "\"" + Exe + "\" --tray"; } }
        static string OldRunValue { get { return "\"" + OldExe + "\" --tray"; } }
        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        /// <summary>Ставит или обновляет программу. Файл настроек при обновлении не трогает.</summary>
        public static void Install(bool autostart, bool desktop)
        {
            bool old = OldInstalled;
            Quit("Kraypad", null, QuitMessage);
            if (old) Quit(OldName, OldExe, RegisterWindowMessage(OldName + ".Quit"));
            Directory.CreateDirectory(Dir);
            // Сначала рядом, потом замена: сбой посреди записи не испортит рабочую копию.
            string fresh = Exe + ".new";
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(Payload))
            using (FileStream f = File.Create(fresh)) s.CopyTo(f);
            Retry(delegate { File.Delete(Exe); File.Move(fresh, Exe); });

            string oldSettings = Path.Combine(OldDir, "settings.ini"), settings = Path.Combine(Dir, "settings.ini");
            if (old && !File.Exists(settings) && File.Exists(oldSettings)) File.Copy(oldSettings, settings);

            Link(StartLink);
            if (desktop) Link(DesktopLink); else File.Delete(DesktopLink);

            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (autostart) k.SetValue("Kraypad", RunValue);
                else if (Same(k.GetValue("Kraypad") as string, RunValue)) k.DeleteValue("Kraypad", false);

            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "Kraypad");
                k.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("Publisher", "Roverskiy");
                k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + Exe + "\" --uninstall --quiet");
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            if (old) RemoveOld();
        }

        /// <summary>Убирает копию под прежним именем: файлы, ярлыки, автозапуск и запись в списке программ.</summary>
        static void RemoveOld()
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (Same(k.GetValue(OldName) as string, OldRunValue)) k.DeleteValue(OldName, false);
            File.Delete(OldStartLink);
            File.Delete(OldDesktopLink);
            Retry(delegate { File.Delete(OldExe); });
            File.Delete(Path.Combine(OldDir, "settings.ini"));
            if (Directory.GetFileSystemEntries(OldDir).Length == 0) Directory.Delete(OldDir);
            Registry.CurrentUser.DeleteSubKeyTree(OldUninstallKey, false);
        }

        /// <summary>Запущена ли именно установленная копия. Переносную копию из другой папки удалять нельзя.</summary>
        public static bool RunningInstalled { get { return Same(Assembly.GetExecutingAssembly().Location, Exe); } }

        /// <summary>Убирает всё, что создала установка. Свой exe стирается уже после выхода.</summary>
        public static void Uninstall()
        {
            Quit("Kraypad", Exe, QuitMessage);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (Same(k.GetValue("Kraypad") as string, RunValue)) k.DeleteValue("Kraypad", false);
            File.Delete(StartLink);
            File.Delete(DesktopLink);
            File.Delete(Path.Combine(Dir, "settings.ini"));
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);

            // Папка удаляется, только если в ней не осталось чужих файлов.
            string cmd = "/d /c \"for /l %i in (1,1,20) do @(ping -n 2 127.0.0.1 >nul & del /q \"" + Exe + "\" 2>nul & if not exist \"" + Exe + "\" (rd \"" + Dir + "\" 2>nul & exit))\"";
            Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        }

        public static void Start(string args) { Process.Start(new ProcessStartInfo(Exe, args) { UseShellExecute = false, WorkingDirectory = Dir }); }

        /// <summary>Просит работающий Kraypad закрыться, а если он не отвечает, завершает его.</summary>
        /// <param name="path">Только копия по этому пути. null: любая.</param>
        static void Quit(string name, string path, uint message)
        {
            int self = Process.GetCurrentProcess().Id;
            foreach (Process p in Process.GetProcessesByName(name))
                using (p)
                    try
                    {
                        if (p.Id == self || p.SessionId != Process.GetCurrentProcess().SessionId) continue;
                        if (path != null && !Same(p.MainModule.FileName, path)) continue;
                        PostMessage((IntPtr)0xFFFF, message, (IntPtr)p.Id, IntPtr.Zero);
                        if (!p.WaitForExit(2500)) { p.Kill(); p.WaitForExit(2500); }
                    }
                    catch (InvalidOperationException) { } // уже закрылся
                    catch (System.ComponentModel.Win32Exception) { }
        }

        /// <summary>Сообщение «закройся», в wParam номер процесса.</summary>
        public static readonly uint QuitMessage = RegisterWindowMessage("Kraypad.Quit");

        static void Retry(Action a)
        {
            for (int i = 0; ; i++)
                try { a(); return; }
                catch (Exception e)
                {
                    if (i == 9 || !(e is IOException || e is UnauthorizedAccessException)) throw;
                    System.Threading.Thread.Sleep(200); // файл ещё держит антивирус или закрывающаяся копия
                }
        }

        static void Link(string file)
        {
            var link = (IShellLinkW)new ShellLink();
            link.SetPath(Exe);
            link.SetWorkingDirectory(Dir);
            link.SetDescription("Жесты по краям и углам тачпада");
            ((IPersistFile)link).Save(file, true);
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder f, int n, IntPtr data, uint flags);
            void GetIDList(out IntPtr id);
            void SetIDList(IntPtr id);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetHotkey(out short k);
            void SetHotkey(short k);
            void GetShowCmd(out int c);
            void SetShowCmd(int c);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, out int i);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint r);
            void Resolve(IntPtr h, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    }
}
