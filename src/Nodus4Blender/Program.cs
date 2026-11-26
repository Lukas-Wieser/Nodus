using System;
using Nodus.Blender;

namespace Nodus4Blender
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try { BlenderInstaller.UpdateInstalled(); } catch { }   // installed bridge addon follows this Nodus version
            return
#if NETFRAMEWORK
            Nodus.Editor.Program.Run(args, new BlenderHost());               // WPF (Windows)
#else
            Nodus.Editor.Avalonia.AvaloniaEditor.Run(args, new BlenderHost()); // Avalonia (Linux, Windows, macOS)
#endif
        }
    }
}
