using System;
using System.Collections.Generic;
using Nodus.Core.Hosting;

namespace Nodus4Tekla
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            // must run before any Tekla type is touched
            TeklaAssemblyResolver.Install(AppDomain.CurrentDomain.BaseDirectory);
            return Nodus.Editor.Program.Run(args, new TeklaHost());
        }
    }

    /// <summary>Host adapter of Nodus4Tekla. Tekla types are only touched inside the methods (after the resolver is installed).</summary>
    public sealed class TeklaHost : HostAdapterBase
    {
        public override string Name => "Tekla";
        public override string NodeIdPrefix => "tekla.";
        protected override IEnumerable<string> RunExcluded => new[] { "tekla.model.delete" };

        public override bool CheckConnection(out string detail)
        {
            var ok = Nodus.Tekla.TeklaContext.IsConnected;
            detail = ok ? null : Nodus.Tekla.TeklaContext.LastError;
            return ok;
        }

        public override string Diagnostics() => TeklaAssemblyResolver.Diagnostics();
    }
}
