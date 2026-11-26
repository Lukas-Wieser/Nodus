using System;
using Nodus.FreeCAD;

namespace Nodus4FreeCAD
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try { BridgeInstaller.UpdateInstalled(); } catch { }   // installed bridge addon follows this Nodus version
            return
#if NETFRAMEWORK
            Nodus.Editor.Program.Run(args, new FreeCadHost());               // WPF (Windows)
#else
            Nodus.Editor.Avalonia.AvaloniaEditor.Run(args, new FreeCadHost()); // Avalonia (Linux, Windows, macOS)
#endif
        }
    }
}
