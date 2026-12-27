using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // SG015: an expensive call reachable from a per-frame event (Update, FixedUpdate, LateUpdate)
    // or from the body of a loop.
    public static class HotContextAnalysis
    {
        public static List<Finding> Analyze(GraphModel graph, ValueConsumers.Index consumersIndex = null, ControlFlowIndex control = null)
        {
            var result = new List<Finding>();
            if (!graph.hasControlPorts)
                return result;
            var expensive = graph.nodes.Where(n => n.expensiveReason != null).ToList();
            if (expensive.Count == 0)
                return result;

            control = control ?? new ControlFlowIndex(graph);
            consumersIndex = consumersIndex ?? new ValueConsumers.Index(graph);
            var global = control.Paths(control.roots);

            // Hot seeds: outputs of frame events and bodies of reachable loops.
            var seeds = new List<string>();
            foreach (var n in graph.nodes)
            {
                if (n.frameEvent)
                    seeds.AddRange(n.controlOutputs.Select(p => ControlFlowIndex.Out(n.id, p)));
                if (n.loop && n.loopBody != null && n.controlInputs.Any(p => global.ContainsKey(ControlFlowIndex.In(n.id, p))))
                    seeds.Add(ControlFlowIndex.Out(n.id, n.loopBody));
            }
            var hot = control.Paths(seeds);

            foreach (var n in expensive)
            {
                // An expensive node runs when its control input fires or when a consumer pulls its lazy output.
                var consumers = new HashSet<string>(n.controlInputs.Select(p => ControlFlowIndex.In(n.id, p)));
                foreach (var output in n.lazyOutputs)
                    consumers.UnionWith(consumersIndex.Find(n.id, output));
                var witness = consumers.OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault(hot.ContainsKey);
                if (witness == null)
                    continue;
                var finding = SemanticRules.Finding(graph, "SG015", "Info",
                    n.expensiveReason + " This is a context-based cost candidate, not a measured slowdown; runtime caching may change evaluation frequency.",
                    n.id);
                finding.evidenceKind = "hot-context";
                finding.evidenceNodeIds = control.Witness(hot, witness);
                result.Add(finding);
            }
            return result;
        }
    }
}
