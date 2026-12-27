using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // Port-level control-flow graph shared by the semantic rules. Vertices are control ports
    // ("node:in:port" / "node:out:port"); edges are internal transitions and connections.
    // With prune=true, outputs proved infeasible by constant conditions are removed.
    public sealed class ControlFlowIndex
    {
        public readonly Dictionary<string, List<string>> edges = new Dictionary<string, List<string>>();
        public readonly Dictionary<string, string> owners = new Dictionary<string, string>();
        public readonly List<string> roots = new List<string>();
        public static string In(string id, string port) { return id.Length + ":" + id + ":in:" + port; }
        public static string Out(string id, string port) { return id.Length + ":" + id + ":out:" + port; }

        public ControlFlowIndex(GraphModel graph, bool prune = true)
        {
            foreach (var n in graph.nodes)
            {
                foreach (var p in n.controlInputs) Add(In(n.id, p), n.id);
                foreach (var p in n.controlOutputs) { var k = Out(n.id, p); Add(k, n.id); if (n.entry) roots.Add(k); }
                foreach (var t in n.transitions)
                    if (!prune || t.output != n.infeasibleControlOutput) edges[In(n.id, t.input)].Add(Out(n.id, t.output));
            }
            foreach (var e in graph.edges.Where(e => !e.data)) edges[Out(e.source, e.sourcePort)].Add(In(e.target, e.targetPort));
        }

        void Add(string key, string owner) { edges.Add(key, new List<string>()); owners.Add(key, owner); }

        // Breadth-first search; returns the predecessor of every reached port (null for a start port).
        public Dictionary<string, string> Paths(IEnumerable<string> starts, Func<string, string, bool> blocked = null)
        {
            var previous = new Dictionary<string, string>(); var queue = new Queue<string>();
            foreach (var start in starts) if (edges.ContainsKey(start) && !previous.ContainsKey(start)) { previous[start] = null; queue.Enqueue(start); }
            while (queue.Count > 0)
            {
                var p = queue.Dequeue(); foreach (var next in edges[p])
                    if (!previous.ContainsKey(next) && (blocked == null || !blocked(p, next))) { previous[next] = p; queue.Enqueue(next); }
            }
            return previous;
        }

        public HashSet<string> ReachedNodes() { return new HashSet<string>(Paths(roots).Keys.Select(k => owners[k])); }

        // Node sequence of the path that reached `target`, without consecutive duplicates.
        public List<string> Witness(Dictionary<string, string> previous, string target)
        {
            var list = new List<string>(); for (var p = target; p != null; p = previous[p]) list.Add(owners[p]); list.Reverse();
            return list.Where((id, i) => i == 0 || list[i - 1] != id).ToList();
        }

        // 0.17: integer-indexed copy of the same port graph for repeated state searches
        // (SG013 runs one search per dereference). Built lazily, identical semantics.
        public sealed class Compiled
        {
            public string[] ports; public string[] owner; public bool[] isInput; public int[][] next; public int[] roots;
            public Dictionary<string, int> index;
        }
        Compiled compiled;
        public Compiled Compile()
        {
            if (compiled != null) return compiled;
            var c = new Compiled { ports = edges.Keys.ToArray() };
            c.index = new Dictionary<string, int>(c.ports.Length);
            for (int i = 0; i < c.ports.Length; i++) c.index[c.ports[i]] = i;
            c.owner = c.ports.Select(p => owners[p]).ToArray();
            c.isInput = c.ports.Select(p => { var id = owners[p]; return string.CompareOrdinal(p, id.Length.ToString().Length + 1 + id.Length, ":in:", 0, 4) == 0; }).ToArray();
            c.next = c.ports.Select(p => edges[p].Select(q => c.index[q]).ToArray()).ToArray();
            c.roots = roots.Select(r => c.index[r]).Distinct().ToArray();
            return compiled = c;
        }
    }

    public static class ValueConsumers
    {
        // Shared per-analysis index: one dictionary build per graph instead of one per query,
        // plus memoized answers. Callers must not mutate the graph while an index is in use.
        public sealed class Index
        {
            readonly Dictionary<string, Node> nodes;
            readonly Dictionary<string, Edge[]> links;
            readonly Dictionary<string, HashSet<string>> memo = new Dictionary<string, HashSet<string>>();
            public Index(GraphModel graph)
            {
                nodes = graph.nodes.ToDictionary(n => n.id);
                links = graph.edges.Where(e => e.data).GroupBy(e => ValueFlowAnalysis.Key(e.source, e.sourcePort)).ToDictionary(g => g.Key, g => g.ToArray());
            }
            // Control inputs that (directly or through lazy value nodes) evaluate the given value output.
            public HashSet<string> Find(string node, string output)
            {
                var start = ValueFlowAnalysis.Key(node, output);
                if (memo.TryGetValue(start, out var cached)) return cached;
                var result = new HashSet<string>(); var seen = new HashSet<string>(); var stack = new Stack<string>(); stack.Push(start);
                while (stack.Count > 0)
                {
                    var key = stack.Pop(); if (!seen.Add(key) || !links.TryGetValue(key, out var outgoing)) continue;
                    foreach (var e in outgoing)
                    {
                        var n = nodes[e.target]; foreach (var r in n.valueRequirements)
                        {
                            if (r.input != e.targetPort) continue;
                            if (r.destinationIsControl) result.Add(ControlFlowIndex.In(n.id, r.destination));
                            else if (!n.executable || n.lazyOutputs.Contains(r.destination)) stack.Push(ValueFlowAnalysis.Key(n.id, r.destination));
                        }
                    }
                }
                memo[start] = result; return result;
            }
        }
        // Reference implementation without an index (used by tests as an oracle).
        public static HashSet<string> Find(GraphModel graph, string node, string output)
        { return new HashSet<string>(new Index(graph).Find(node, output)); }
    }
}
