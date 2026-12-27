using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // SG009 (direct form): an assignment followed by a straight chain of assignments that
    // overwrites the same variable before any detected read.
    public static class RedundantAssignmentAnalysis
    {
        public static List<Finding> Analyze(GraphModel graph, HashSet<string> reachable)
        {
            var result = new List<Finding>();
            // Reuse the root-graph semantics gate (dynamic names / incomplete extraction).
            if (!graph.hasControlPorts || !graph.variableOrderSupported)
                return result;

            var nodes = graph.nodes.ToDictionary(n => n.id);
            var next = graph.edges.Where(e => !e.data)
                .GroupBy(e => e.source)
                .ToDictionary(g => g.Key, g => g.ToArray());
            var dependencies = ValueDependencies.Sources(graph);
            var usedOutputs = new HashSet<string>(graph.edges.Where(e => e.data).Select(e => e.source));

            foreach (var first in graph.nodes.Where(n => reachable.Contains(n.id) && !string.IsNullOrEmpty(n.writesVariable)))
            {
                // A variable writer also exposes the assigned value. Preserve any use of that output.
                if (usedOutputs.Contains(first.id))
                    continue;

                var path = new List<string> { first.id };
                var visited = new HashSet<string> { first.id };
                var current = first;
                while (next.TryGetValue(current.id, out var links) && links.Length == 1)
                {
                    var edge = links[0];
                    var target = nodes[edge.target];
                    if (edge.sourcePort != current.assignedOutput || edge.targetPort != target.assignInput)
                        break;
                    if (!visited.Add(target.id) || string.IsNullOrEmpty(target.writesVariable))
                        break;
                    // Stop unless this is exactly one known assignment transition.
                    if (target.transitions.Count != 1
                        || target.transitions[0].input != target.assignInput
                        || target.transitions[0].output != target.assignedOutput)
                        break;
                    // Conservative dependency search: any getter of this variable, or any unit with
                    // unmodeled effects in the replacement value, counts as an observation.
                    if (ValueDependencies.Observes(target.id, first.writesVariable, nodes, dependencies))
                        break;

                    path.Add(target.id);
                    if (target.writesVariable == first.writesVariable)
                    {
                        result.Add(new Finding
                        {
                            rule = "SG009",
                            severity = "Info",
                            graphPath = graph.path,
                            nodeIds = new List<string> { first.id, target.id },
                            evidenceKind = "assignment-chain",
                            evidenceNodeIds = path,
                            message = "The value written to '" + (first.variableDisplayName ?? first.writesVariable)
                                + "' is overwritten along this direct assignment chain before any detected read. "
                                + "The first assignment may be redundant. Before removing it, check whether evaluating "
                                + "its value is intentional or can fail. This is an optimization candidate, not proof of incorrect behavior."
                        });
                        break;
                    }
                    current = target;
                }
            }
            return result;
        }
    }

    // Shared helper for SG009 (direct chain and branch forms): does a node's value input
    // (transitively) observe a variable?
    public static class ValueDependencies
    {
        public static Dictionary<string, string[]> Sources(GraphModel graph)
        {
            return graph.edges.Where(e => e.data)
                .GroupBy(e => e.target)
                .ToDictionary(g => g.Key, g => g.Select(e => e.source).ToArray());
        }

        // Any getter of the variable, or any unit with unmodeled effects among the value
        // dependencies of `start` (excluding `start` itself), counts as an observation.
        public static bool Observes(string start, string variable, Dictionary<string, Node> nodes,
            Dictionary<string, string[]> dependencies, Dictionary<string, bool> memo = null)
        {
            var key = start.Length + ":" + start + ":" + variable;
            if (memo != null && memo.TryGetValue(key, out var known))
                return known;

            var seen = new HashSet<string>();
            var pending = new Stack<string>();
            pending.Push(start);
            var found = false;
            while (pending.Count > 0)
            {
                var id = pending.Pop();
                if (!seen.Add(id))
                    continue;
                var n = nodes[id];
                if (n.readsVariable == variable || (id != start && n.unknownEffects))
                {
                    found = true;
                    break;
                }
                if (dependencies.TryGetValue(id, out var inputs))
                    foreach (var input in inputs)
                        pending.Push(input);
            }
            if (memo != null)
                memo[key] = found;
            return found;
        }
    }
}
