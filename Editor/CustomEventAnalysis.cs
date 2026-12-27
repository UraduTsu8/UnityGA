using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // SG016: Custom Event contract across all analyzed graphs. A trigger is compared with the
    // listeners on the same statically known target; names are trimmed and case-insensitive,
    // as at runtime. Unknown names or targets suppress any claim.
    public static class CustomEventAnalysis
    {
        sealed class Endpoint { public GraphModel graph; public Node node; public string name; }

        public static List<Finding> Analyze(IEnumerable<GraphModel> graphs)
        {
            var all = new List<Endpoint>(); var result = new List<Finding>();
            foreach (var graph in graphs)
            {
                var values = new ValueFlowAnalysis(graph); values.ApplyBranches(graph);
                var reached = graph.hasControlPorts ? new ControlFlowIndex(graph).ReachedNodes() : new HashSet<string>(graph.nodes.Select(n => n.id));
                foreach (var n in graph.nodes.Where(n => n.eventRole != null))
                {
                    if (n.eventRole == "trigger" && !reached.Contains(n.id)) continue;
                    var name = values.Input(n, n.eventNamePort);
                    if (name?.kind != "string") graph.semanticNotes.Add("Custom Event name is unknown at " + n.id + "; name/arity checks are incomplete for this endpoint.");
                    all.Add(new Endpoint { graph = graph, node = n, name = name?.kind == "string" ? name.text?.Trim() : null });
                }
            }

            foreach (var trigger in all.Where(e => e.node.eventRole == "trigger" && e.name != null && e.node.eventTarget != null))
            {
                var listeners = all.Where(e => e.node.eventRole == "listener" && e.node.eventTarget == trigger.node.eventTarget).ToArray();
                var matches = listeners.Where(e => e.name != null && string.Equals(e.name, trigger.name, StringComparison.OrdinalIgnoreCase)).ToArray();

                // No listener with this name on this target.
                if (matches.Length == 0)
                {
                    if (listeners.Any(e => e.name == null) || all.Any(e => e.node.eventRole == "listener" && e.node.eventTarget == null)) continue;
                    string names = string.Join(", ", listeners.Where(e => e.name != null).Select(e => e.name).Distinct().Take(8));
                    result.Add(SemanticRules.Finding(trigger.graph, "SG016", "Info", "No matching Custom Event listener for '" + trigger.name + "' was found on this resolved target within the analyzed assets. Check spelling" + (names.Length > 0 ? " (available names: " + names + ")" : "") + ". A listener in another asset, scene or C# code may be intentional; absence here is not proof of a runtime failure.", trigger.node.id));
                }

                // Argument count differs: too few is a Warning, too many is Info.
                foreach (var listener in matches.Where(e => e.node.eventArgumentCount != trigger.node.eventArgumentCount))
                {
                    bool tooFew = trigger.node.eventArgumentCount < listener.node.eventArgumentCount;
                    var f = SemanticRules.Finding(trigger.graph, "SG016", tooFew ? "Warning" : "Info",
                        "Custom Event '" + trigger.name + "' sends " + trigger.node.eventArgumentCount + " arguments, but listener " + listener.graph.path + " / " + listener.node.id + " declares " + listener.node.eventArgumentCount + ". " + (tooFew ? "If this listener runs, required argument positions are missing." : "Extra arguments are not read by this listener; verify the intended contract."),
                        trigger.graph == listener.graph ? new[] { trigger.node.id, listener.node.id } : new[] { trigger.node.id });
                    result.Add(f);
                }
            }
            return result;
        }
    }
}
