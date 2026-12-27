using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // SG008. Existential path analysis: for each undeclared read, search control paths that avoid
    // the matching assignment transition. Value requirements identify the consuming control input.
    // 0.17: a unit with unmodeled effects is a local barrier (it might assign the variable),
    // so no path is continued through it; the rest of the graph is still analyzed.
    public static class VariableOrderAnalysis
    {
        static string Key(string node, string direction, string port) { return node.Length + ":" + node + ":" + direction + ":" + port; }

        public static List<Finding> Analyze(GraphModel graph)
        {
            var result = new List<Finding>();
            if (!graph.hasControlPorts || !graph.variableOrderSupported) return result;
            var nodes = graph.nodes.ToDictionary(n => n.id);
            var initialized = new HashSet<string>(graph.initializedVariables, StringComparer.Ordinal);

            // Port-level control graph; barriers keep their inputs but do not pass control through.
            var edges = new Dictionary<string, List<string>>();
            var owners = new Dictionary<string, string>();
            var seeds = new List<string>();
            foreach (var n in graph.nodes)
            {
                foreach (var p in n.controlInputs) AddVertex(edges, owners, Key(n.id, "in", p), n.id);
                foreach (var p in n.controlOutputs)
                {
                    var key = Key(n.id, "out", p); AddVertex(edges, owners, key, n.id);
                    if (n.entry) seeds.Add(key);
                }
                if (n.unknownEffects) continue; // Barrier: its inputs remain consumers, its outputs are not reached through it.
                foreach (var t in n.transitions.Where(t => t.output != n.infeasibleControlOutput)) edges[Key(n.id, "in", t.input)].Add(Key(n.id, "out", t.output));
            }
            foreach (var e in graph.edges.Where(e => !e.data)) edges[Key(e.source, "out", e.sourcePort)].Add(Key(e.target, "in", e.targetPort));

            // Value propagation follows declared input -> output requirements, not all node outputs.
            var valueEdges = new Dictionary<string, List<Edge>>();
            foreach (var e in graph.edges.Where(e => e.data))
            {
                var k = Key(e.source, "value", e.sourcePort ?? "");
                if (!valueEdges.ContainsKey(k)) valueEdges[k] = new List<Edge>();
                valueEdges[k].Add(e);
            }
            var incoming = graph.edges.Where(e => e.data).GroupBy(e => e.target).ToDictionary(g => g.Key, g => g.Select(e => e.source).ToArray());
            var opaque = new Dictionary<string, bool>();

            foreach (var group in graph.nodes.Where(n => !string.IsNullOrEmpty(n.readsVariable) && !n.variableFallback)
                .GroupBy(n => n.readsVariable, StringComparer.Ordinal))
            {
                if (initialized.Contains(group.Key)) continue;
                Dictionary<string, string> previous = null;
                foreach (var read in group)
                {
                    var consumers = Consumers(read, nodes, valueEdges);
                    // A lazily evaluated unmodeled value unit in the same consumer could assign first; skip such consumers.
                    consumers.RemoveWhere(c => owners.TryGetValue(c, out var consumerOwner) && Opaque(consumerOwner, nodes, incoming, opaque));
                    if (consumers.Count == 0) continue;
                    if (previous == null)
                    {
                        // Breadth-first search from every event, never crossing an assignment of this variable.
                        previous = new Dictionary<string, string>();
                        var queue = new Queue<string>();
                        foreach (var seed in seeds) if (!previous.ContainsKey(seed)) { previous[seed] = null; queue.Enqueue(seed); }
                        while (queue.Count > 0)
                        {
                            var port = queue.Dequeue();
                            var owner = nodes[owners[port]];
                            foreach (var next in edges[port])
                            {
                                // Read at assign input is evaluated BEFORE this transition writes the variable.
                                if (owner.writesVariable == read.readsVariable && port == Key(owner.id, "in", owner.assignInput) && next == Key(owner.id, "out", owner.assignedOutput)) continue;
                                if (previous.ContainsKey(next)) continue;
                                previous[next] = port; queue.Enqueue(next);
                            }
                        }
                    }
                    foreach (var consumer in consumers.OrderBy(x => x, StringComparer.Ordinal))
                    {
                        if (!previous.ContainsKey(consumer)) continue;
                        var path = new List<string>();
                        for (var p = consumer; p != null; p = previous[p]) path.Add(p);
                        path.Reverse();
                        var witness = new List<string>();
                        foreach (var p in path) if (witness.Count == 0 || witness[witness.Count - 1] != owners[p]) witness.Add(owners[p]);
                        result.Add(new Finding
                        {
                            rule = "SG008", severity = "Warning", graphPath = graph.path,
                            evidenceKind = "control-path", nodeIds = new[] { read.id, owners[consumer] }.Distinct().ToList(), evidenceNodeIds = witness, evidencePorts = path,
                            message = "Variable '" + (read.variableDisplayName ?? read.readsVariable) + "' has no applicable default, and this control path reaches a value consumer without assigning it first. Assign it on every incoming path or provide a default/fallback. Each event is treated as a possible first invocation; external initialization and branch feasibility require review."
                        });
                    }
                }
            }
            return result;
        }

        // True when a non-executable unit with unmodeled effects feeds this node lazily.
        static bool Opaque(string id, Dictionary<string, Node> nodes, Dictionary<string, string[]> incoming, Dictionary<string, bool> memo)
        {
            if (memo.TryGetValue(id, out var known)) return known;
            var seen = new HashSet<string> { id }; var pending = new Stack<string>(); pending.Push(id); bool found = false;
            while (pending.Count > 0 && !found)
            {
                var current = pending.Pop(); if (!incoming.TryGetValue(current, out var sources)) continue;
                foreach (var s in sources)
                {
                    if (!nodes.TryGetValue(s, out var source) || source.executable || !seen.Add(s)) continue;
                    if (source.unknownEffects) { found = true; break; }
                    pending.Push(s);
                }
            }
            memo[id] = found; return found;
        }

        // Control inputs whose firing evaluates the getter's value (directly or through pure value nodes).
        static HashSet<string> Consumers(Node read, Dictionary<string, Node> nodes, Dictionary<string, List<Edge>> edges)
        {
            var result = new HashSet<string>(); var seen = new HashSet<string>(); var pending = new Stack<string>();
            pending.Push(Key(read.id, "value", "value"));
            while (pending.Count > 0)
            {
                var port = pending.Pop(); if (!seen.Add(port) || !edges.TryGetValue(port, out var outgoing)) continue;
                foreach (var edge in outgoing)
                {
                    var target = nodes[edge.target];
                    foreach (var relation in target.valueRequirements.Where(r => r.input == edge.targetPort))
                    {
                        if (relation.destinationIsControl) result.Add(Key(target.id, "in", relation.destination));
                        // Control-generated/cached values are not lazily reevaluated through their output.
                        else if (!target.executable) pending.Push(Key(target.id, "value", relation.destination));
                    }
                }
            }
            return result;
        }

        static void AddVertex(Dictionary<string, List<string>> edges, Dictionary<string, string> owners, string key, string owner)
        { edges.Add(key, new List<string>()); owners.Add(key, owner); }
    }
}
