using System;
using System.Collections.Generic;

namespace Nodus.Core.Graph
{
    /// <summary>A custom action a node offers in the editor (context menu).</summary>
    public sealed class NodeCommand
    {
        public NodeCommand(string name, Action execute, string description = null)
        {
            Name = name; Execute = execute; Description = description;
        }
        public string Name { get; }
        public string Description { get; }
        public Action Execute { get; }
    }

    /// <summary>Implemented by nodes that provide extra editor commands.</summary>
    public interface INodeCommands
    {
        IEnumerable<NodeCommand> GetCommands();
    }
}
