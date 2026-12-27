using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    public static class PortReachability
    {
        public static HashSet<string> Compute(GraphModel graph)
        {
            var adjacency = new Dictionary<string, List<string>>();
            var owner = new Dictionary<string, string>();
            var seeds = new Stack<string>();
            var reachedNodes = new HashSet<string>();
            foreach (var node in graph.nodes)
            {
                if (node.entry) reachedNodes.Add(node.id);
                foreach (var input in node.controlInputs)
                {
                    var key = ControlFlowIndex.In(node.id, input);
                    adjacency.Add(key, new List<string>()); owner.Add(key, node.id);
                }
                foreach (var output in node.controlOutputs)
                {
                    var key = ControlFlowIndex.Out(node.id, output);
                    adjacency.Add(key, new List<string>()); owner.Add(key, node.id);
                    if (node.entry) seeds.Push(key);
                }
                foreach (var relation in node.transitions)
                    Add(adjacency, ControlFlowIndex.In(node.id, relation.input), ControlFlowIndex.Out(node.id, relation.output));
            }
            foreach (var edge in graph.edges.Where(edge => !edge.data))
                Add(adjacency, ControlFlowIndex.Out(edge.source, edge.sourcePort), ControlFlowIndex.In(edge.target, edge.targetPort));
            var visited = new HashSet<string>();
            while (seeds.Count > 0)
            {
                var port = seeds.Pop();
                if (!visited.Add(port)) continue;
                reachedNodes.Add(owner[port]);
                foreach (var next in adjacency[port]) if (!visited.Contains(next)) seeds.Push(next);
            }
            return reachedNodes;
        }
        static void Add(Dictionary<string, List<string>> graph, string source, string target)
        {
            if (!graph.ContainsKey(source) || !graph.ContainsKey(target))
                throw new ArgumentException("Unknown control port in transition: " + source + " -> " + target);
            graph[source].Add(target);
        }
    }
}
