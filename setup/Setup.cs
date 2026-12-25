using System;

namespace Kraypad
{
    /// <summary>Точка входа установщика. Сама программа лежит внутри ресурсом payload.exe.</summary>
    static class Setup
    {
        [STAThread]
        static int Main(string[] args) { return SetupWindow.Run(args, false); }
    }
}
