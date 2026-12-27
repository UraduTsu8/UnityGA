using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // SG004 (control cycles), SG005 (missing required input), SG006 (zero divisor), SG007 (missing subgraph).
    public static class ExtendedRules
    {
        public static List<Finding> Analyze(GraphModel graph, HashSet<string> reachable, HashSet<string> live, ValueFlowAnalysis values = null)
        {
            var result = new List<Finding>();
            var computedZero = NumericConstantAnalysis.ZeroDivisors(graph);
            foreach (var node in graph.nodes)
            {
                if (reachable.Contains(node.id) || live.Contains(node.id))
                {
                    if (node.missingRequiredInputs.Count > 0)
                        result.Add(Make(graph, "SG005", new[] { node.id },
                            "Missing required inputs: " + string.Join(", ", node.missingRequiredInputs)
                            + ". Connect a value or set the input field. Unity may report the same issue."));

                    bool division = (node.valueOperation == "divide" || (node.valueOperation == "modulo" && node.genericOperation))
                        && node.operationInputs.Count == 2;
                    var divisor = division ? values?.Input(node, node.operationInputs[1]) : null;
                    // Integer zero matters only for Generic units (OperatorUtility keeps int semantics and throws).
                    bool integerZero = node.genericOperation && divisor?.kind == "int" && divisor.integer == 0;
                    bool floatZero = node.valueOperation == "divide" && ValueFlowAnalysis.IsNumeric(divisor, 0) && !integerZero;
                    if (node.zeroDivisor || computedZero.Contains(node.id) || floatZero || integerZero)
                    {
                        var finding = Make(graph, "SG006", new[] { node.id }, integerZero
                            ? "The divisor of this Generic " + (node.valueOperation == "modulo" ? "Modulo" : "Divide")
                              + " node evaluates to integer zero. With integer operands OperatorUtility performs C# integer arithmetic, "
                              + "which throws DivideByZeroException at runtime (with a float operand the result is Infinity or NaN). "
                              + "Change the divisor or guard against zero."
                            : "The divisor evaluates to constant zero through supported float literals/arithmetic. "
                              + "Floating-point division can produce Infinity or NaN. Change the divisor or guard against zero before dividing.");
                        if (computedZero.Contains(node.id))
                            NumericConstantAnalysis.AddEvidence(graph, node, finding);
                        result.Add(finding);
                    }
                }
                if (node.missingSubgraph)
                    result.Add(Make(graph, "SG007", new[] { node.id },
                        "This Subgraph node has no graph assigned. Select a Script Graph Asset or create an embedded graph. "
                        + "Unity may report the same configuration issue."));
            }

            // Cycles use input/output ports, not just nodes: entering turnOn must not imply turnedOff.
            if (!graph.hasControlPorts)
                return result;
            var edges = new Dictionary<string, List<string>>();
            var owner = new Dictionary<string, string>();
            var seeds = new Stack<string>();
            foreach (var n in graph.nodes)
            {
                foreach (var port in n.controlInputs)
                {
                    var id = ControlFlowIndex.In(n.id, port);
                    edges[id] = new List<string>();
                    owner[id] = n.id;
                }
                foreach (var port in n.controlOutputs)
                {
                    var id = ControlFlowIndex.Out(n.id, port);
                    edges[id] = new List<string>();
                    owner[id] = n.id;
                    if (n.entry)
                        seeds.Push(id);
                }
                foreach (var t in n.transitions)
                    edges[ControlFlowIndex.In(n.id, t.input)].Add(ControlFlowIndex.Out(n.id, t.output));
            }
            foreach (var e in graph.edges.Where(e => !e.data))
                edges[ControlFlowIndex.Out(e.source, e.sourcePort)].Add(ControlFlowIndex.In(e.target, e.targetPort));

            var visited = new HashSet<string>();
            while (seeds.Count > 0)
            {
                var id = seeds.Pop();
                if (!visited.Add(id))
                    continue;
                foreach (var next in edges[id])
                    seeds.Push(next);
            }
            var active = edges.Where(p => visited.Contains(p.Key))
                .ToDictionary(p => p.Key, p => p.Value.Where(visited.Contains).ToList());
            foreach (var component in StructuralAnalyzer.Components(active))
                if (component.Count > 1 || active[component[0]].Contains(component[0]))
                    result.Add(Make(graph, "SG004", component.Select(id => owner[id]).Distinct(),
                        "A reachable control path returns to these nodes. Check the exit condition and any waiting logic. "
                        + "This is a possible problem, not proof of an infinite loop."));
            return result;
        }

        static Finding Make(GraphModel g, string rule, IEnumerable<string> nodes, string text)
        {
            return new Finding
            {
                rule = rule,
                severity = "Warning",
                graphPath = g.path,
                nodeIds = nodes.OrderBy(x => x, StringComparer.Ordinal).ToList(),
                message = text
            };
        }
    }
}
