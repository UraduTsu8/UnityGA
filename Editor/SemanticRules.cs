using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // SG010/SG011 (constant condition, blocked branch), SG012 (non-finite float result), SG014 (identity operation).
    public static class SemanticRules
    {
        public static Finding Finding(GraphModel graph, string rule, string severity, string message, params string[] nodes)
        { return new Finding { rule = rule, severity = severity, graphPath = graph.path, message = message, nodeIds = nodes.Distinct().ToList() }; }

        public static List<Finding> Analyze(GraphModel graph, ValueFlowAnalysis values, HashSet<string> reached, HashSet<string> live)
        {
            var result = new List<Finding>(); var byId = graph.nodes.ToDictionary(n => n.id);
            Dictionary<string, Edge[]> controlOut = null;
            foreach (var n in graph.nodes)
            {
                if (!reached.Contains(n.id) && !live.Contains(n.id)) continue;

                // SG010 / SG011
                if (n.branchCondition != null)
                {
                    var condition = values.Input(n, n.branchCondition);
                    if (condition?.kind == "bool")
                    {
                        result.Add(Finding(graph, "SG010", "Info", "The condition is always " + condition.boolean.ToString().ToLowerInvariant() + " under the supported constant expressions. Check for a forgotten condition or simplify this branch.", n.id));
                        var blocked = condition.boolean ? n.falseOutput : n.trueOutput;
                        if (controlOut == null) controlOut = graph.edges.Where(e => !e.data).GroupBy(e => ValueFlowAnalysis.Key(e.source, e.sourcePort)).ToDictionary(g => g.Key, g => g.ToArray());
                        controlOut.TryGetValue(ValueFlowAnalysis.Key(n.id, blocked), out var outgoing);
                        if (outgoing != null && outgoing.Length > 0)
                            result.Add(Finding(graph, "SG011", "Warning", "The '" + blocked + "' branch cannot be taken because the condition is constant. Other incoming paths may still reach its target nodes.", new[] { n.id }.Concat(outgoing.Where(e => !reached.Contains(e.target)).Select(e => e.target)).ToArray()));
                    }
                }

                // SG012: NaN or Infinity not caused by a zero divisor (that case is SG006).
                if (n.valueOperation != null && values.outputs.TryGetValue(ValueFlowAnalysis.Key(n.id, n.valueOutput), out var computed)
                    && computed.kind == "float" && !ValueFlowAnalysis.Finite(computed.number) && n.valueOperation != "literal")
                {
                    var divisor = n.operationInputs.Count == 2 ? values.Input(n, n.operationInputs[1]) : null;
                    bool zeroDivision = n.valueOperation == "divide" && ValueFlowAnalysis.IsNumeric(divisor, 0);
                    if (!zeroDivision) result.Add(Finding(graph, "SG012", "Warning", "This constant operation produces " + (float.IsNaN(computed.number) ? "NaN" : "Infinity") + " with float arithmetic. Check the operands and operation range.", n.id));
                }

                // SG014: x+0, 0+x, x-0, x*1, 1*x, x/1
                if (n.operationInputs.Count == 2)
                {
                    var a = values.Input(n, n.operationInputs[0]); var b = values.Input(n, n.operationInputs[1]);
                    bool zeroA = ValueFlowAnalysis.IsNumeric(a, 0), zeroB = ValueFlowAnalysis.IsNumeric(b, 0);
                    bool oneA = ValueFlowAnalysis.IsNumeric(a, 1), oneB = ValueFlowAnalysis.IsNumeric(b, 1);
                    if ((n.valueOperation == "add" && (zeroA || zeroB)) || (n.valueOperation == "subtract" && zeroB)
                        || (n.valueOperation == "multiply" && (oneA || oneB)) || (n.valueOperation == "divide" && oneB))
                        result.Add(Finding(graph, "SG014", "Info", "This arithmetic node uses an identity operand (adding/subtracting zero or multiplying/dividing by one). Consider using the original value. Review float signed-zero/NaN behavior, Generic type conversion and input evaluation before simplifying; no automatic rewrite is applied.", n.id));
                }

                // SG014: Not(Not(x))
                if (n.valueOperation == "not" && n.operationInputs.Count == 1)
                {
                    var edge = values.Connection(n.id, n.operationInputs[0]);
                    if (edge != null && byId[edge.source].valueOperation == "not" && edge.sourcePort == byId[edge.source].valueOutput)
                        result.Add(Finding(graph, "SG014", "Info", "Two consecutive Not nodes return the original Boolean value. Use the original input if the intermediate result is not needed elsewhere.", edge.source, n.id));
                }
            }
            return result;
        }
    }
}
