using System;
using System.Collections.Generic;

namespace Nodus.Core.Graph
{
    /// <summary>A named, coloured frame around nodes. Purely visual.</summary>
    public sealed class NodeGroup
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = "Group";
        /// <summary>Colour as #RRGGBB.</summary>
        public string Color { get; set; } = "#5B8DEF";
        public HashSet<Guid> Members { get; } = new HashSet<Guid>();
    }
}
