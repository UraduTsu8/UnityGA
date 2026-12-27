using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // SG009 (branch form). Must-overwrite fixed point: every finite successor must be safe.
    // Exit, read, unknown effects and cycles prevent a proof. No assumption about event ordering.
    public static class BranchDeadStoreAnalysis
    {
        public static List<Finding> Analyze(GraphModel graph, HashSet<string> reached, ControlFlowIndex flow = null)
        {
            var result = new List<Finding>();
            if (!graph.hasControlPorts || !graph.variableOrderSupported
                || !graph.nodes.Any(n => n.branchCondition != null || n.boundary))
                return result;

            flow = flow ?? new ControlFlowIndex(graph);
            var nodes = graph.nodes.ToDictionary(n => n.id);
            var compiled = flow.Compile();
            var dependencies = ValueDependencies.Sources(graph);
            var used = new HashSet<string>(graph.edges.Where(e => e.data).Select(e => e.source));
            var memo = new Dictionary<string, bool>();

            foreach (var first in graph.nodes.Where(n => n.writesVariable != null && reached.Contains(n.id) && !used.Contains(n.id)))
            {
                string start = ControlFlowIndex.Out(first.id, first.assignedOutput);
                if (!flow.edges.ContainsKey(start))
                    continue;

                // Collect the finite region after the assignment, stopping at overwrites and observations.
                var links = new Dictionary<string, List<string>>();
                var killed = new Dictionary<string, string>();
                var todo = new Stack<string>();
                todo.Push(start);
                var seen = new HashSet<string>();
                bool branchSeen = false;
                while (todo.Count > 0)
                {
                    var port = todo.Pop();
                    if (!seen.Add(port))
                        continue;
                    var n = nodes[flow.owners[port]];
                    var isInput = compiled.isInput[compiled.index[port]];
                    if (isInput)
                    {
                        if (n.id == first.id || n.unknownEffects || n.loop
                            || ValueDependencies.Observes(n.id, first.writesVariable, nodes, dependencies, memo))
                            continue;
                        if (n.writesVariable == first.writesVariable && port == ControlFlowIndex.In(n.id, n.assignInput))
                        {
                            killed[port] = n.id;
                            continue;
                        }
                        if (n.branchCondition != null || n.boundary)
                            branchSeen = true;
                        if (n.writesVariable == null && n.branchCondition == null && n.guardInput == null && !n.boundary)
                            continue;
                    }
                    // A stock control output has at most one outgoing connection.
                    if (!isInput && flow.edges[port].Count > 1)
                        continue;
                    links[port] = flow.edges[port];
                    foreach (var next in links[port])
                        todo.Push(next);
                }
                if (!branchSeen)
                    continue;

                // Greatest fixed point of "every successor is safe".
                var safe = new HashSet<string>(killed.Keys);
                bool changed;
                do
                {
                    changed = false;
                    foreach (var pair in links)
                        if (pair.Value.Count > 0 && pair.Value.All(safe.Contains))
                            changed |= safe.Add(pair.Key);
                } while (changed);
                if (!safe.Contains(start))
                    continue;

                var writers = killed.Values.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                var finding = SemanticRules.Finding(graph, "SG009", "Info",
                    "Every modeled branch after this assignment overwrites '" + (first.variableDisplayName ?? first.writesVariable)
                    + "' before a detected read or exit. The earlier stored value is unused. Review side effects or failures "
                    + "in the value expression before removing the assignment.",
                    new[] { first.id }.Concat(writers).ToArray());
                finding.evidenceKind = "overwrite-subgraph";
                finding.evidenceNodeIds = new[] { first.id }.Concat(seen.Select(p => flow.owners[p])).Distinct().ToList();
                result.Add(finding);
            }
            return result;
        }
    }
}
