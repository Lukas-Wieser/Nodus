using System;
using Nodus.FreeCAD;

namespace Nodus4FreeCAD
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args) => Nodus.Editor.Program.Run(args, new FreeCadHost());
    }
}
