using System;
using Nodus.Blender;

namespace Nodus4Blender
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args) => Nodus.Editor.Program.Run(args, new BlenderHost());
    }
}
