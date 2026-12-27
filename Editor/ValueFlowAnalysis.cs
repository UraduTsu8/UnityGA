using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // Constant propagation over value ports on a flat lattice: a port is either a known constant
    // (float, int, bool, string, null) or unknown (absent from `outputs`). Never runs graph code.
    public sealed class ValueFlowAnalysis
    {
        public readonly Dictionary<string, ConstantValue> outputs = new Dictionary<string, ConstantValue>();
        readonly Dictionary<string, Edge[]> incoming;
        readonly Dictionary<string, Node> nodes;
        public static string Key(string node, string port) { return node.Length + ":" + node + ":" + (port ?? ""); }

        public ValueFlowAnalysis(GraphModel graph)
        {
            nodes = graph.nodes.ToDictionary(n => n.id);
            incoming = graph.edges.Where(e => e.data).GroupBy(e => Key(e.target, e.targetPort)).ToDictionary(g => g.Key, g => g.ToArray());
            var users = graph.edges.Where(e => e.data).GroupBy(e => e.source).ToDictionary(g => g.Key, g => g.Select(e => e.target).Distinct().ToArray());
            // Worklist: a node is (re)evaluated when one of its producers becomes known.
            var queue = new Queue<Node>(graph.nodes.Where(n => n.valueOperation != null));
            var waiting = new HashSet<string>(queue.Select(n => n.id));
            while (queue.Count > 0)
            {
                var node = queue.Dequeue(); waiting.Remove(node.id);
                var key = Key(node.id, node.valueOutput); if (outputs.ContainsKey(key)) continue;
                var value = Evaluate(node); if (value == null) continue;
                outputs[key] = value;
                if (users.TryGetValue(node.id, out var consumers)) foreach (var id in consumers)
                        if (nodes.TryGetValue(id, out var target) && target.valueOperation != null && waiting.Add(id)) queue.Enqueue(target);
            }
        }

        public Edge Connection(string node, string port)
        { return incoming.TryGetValue(Key(node, port), out var e) && e.Length == 1 ? e[0] : null; }

        // Known value of an input: from its single connection, otherwise from the inline default.
        public ConstantValue Input(Node node, string port)
        {
            if (incoming.TryGetValue(Key(node.id, port), out var links))
            { return links.Length == 1 && outputs.TryGetValue(Key(links[0].source, links[0].sourcePort), out var v) ? v : null; }
            return node.inputValues.FirstOrDefault(i => i.port == port)?.value;
        }

        public static bool Finite(float n) { return !float.IsNaN(n) && !float.IsInfinity(n); }
        public static bool IsNumber(ConstantValue v) { return v != null && (v.kind == "float" || v.kind == "int"); }
        public static float ToFloat(ConstantValue v) { return v.kind == "int" ? v.integer : v.number; }
        // True when v is a numeric constant equal to k (float or int representation).
        public static bool IsNumeric(ConstantValue v, int k) { return v != null && ((v.kind == "float" && v.number == k) || (v.kind == "int" && v.integer == k)); }
        // Same formula as UnityEngine.Mathf.Approximately, reproduced to keep this class Unity-free.
        public static bool Approximately(float a, float b)
        { return Math.Abs(b - a) < Math.Max(1e-06f * Math.Max(Math.Abs(a), Math.Abs(b)), float.Epsilon * 8f); }

        ConstantValue Evaluate(Node n)
        {
            if (n.valueOperation == "literal") return n.literalValue;
            var args = n.operationInputs.Select(p => Input(n, p)).ToArray();
            // Only sound short-circuit results are folded; evaluating an unknown left operand may fail.
            if (n.valueOperation == "and" && args.Length == 2 && args[0]?.kind == "bool" && !args[0].boolean) return ConstantValue.Bool(false);
            if (n.valueOperation == "or" && args.Length == 2 && args[0]?.kind == "bool" && args[0].boolean) return ConstantValue.Bool(true);
            if (args.Any(a => a == null)) return null;
            if (n.valueOperation == "not" && args.Length == 1 && args[0].kind == "bool") return ConstantValue.Bool(!args[0].boolean);
            if (args.Length != 2) return null;
            var a0 = args[0]; var a1 = args[1];
            if (a0.kind == "bool" && a1.kind == "bool")
            {
                if (n.valueOperation == "and") return ConstantValue.Bool(a0.boolean && a1.boolean);
                if (n.valueOperation == "or") return ConstantValue.Bool(a0.boolean || a1.boolean);
            }
            if (n.valueOperation == "equal" || n.valueOperation == "notEqual")
            {
                // Generic equality (OperatorUtility): same-kind primitives, numeric promotion for int/float.
                bool? same = null;
                if (IsNumber(a0) && IsNumber(a1))
                {
                    if (a0.kind == "int" && a1.kind == "int") same = a0.integer == a1.integer;
                    else if (Finite(ToFloat(a0)) && Finite(ToFloat(a1))) same = ToFloat(a0) == ToFloat(a1);
                }
                else if (a0.kind == "bool" && a1.kind == "bool") same = a0.boolean == a1.boolean;
                else if (a0.kind == "string" && a1.kind == "string") same = string.Equals(a0.text, a1.text, StringComparison.Ordinal);
                else if (a0.kind == "null" && a1.kind == "null") same = true;
                if (same == null) return null;
                return ConstantValue.Bool(n.valueOperation == "equal" ? same.Value : !same.Value);
            }
            if (!IsNumber(a0) || !IsNumber(a1)) return null;
            if (n.genericOperation && a0.kind == "int" && a1.kind == "int") return Integer(n.valueOperation, a0.integer, a1.integer);
            // Scalar units convert int inputs to float; Generic units promote int+float to float.
            float x = ToFloat(a0), y = ToFloat(a1);
            if (!Finite(x) || !Finite(y)) return null;
            switch (n.valueOperation)
            {
                // Sum with exactly two inputs; multi-input Enumerable.Sum semantics are not guessed.
                case "add": return ConstantValue.Number(x + y);
                case "subtract": return ConstantValue.Number(x - y);
                case "multiply": return ConstantValue.Number(x * y);
                case "divide": return ConstantValue.Number(x / y);
                case "modulo": return ConstantValue.Number(x % y);
                case "less": return ConstantValue.Bool(x < y);
                case "greater": return ConstantValue.Bool(x > y);
                case "lessEqual": return ConstantValue.Bool(x <= y);
                case "greaterEqual": return ConstantValue.Bool(x >= y);
                case "approxEqual": return ConstantValue.Bool(Approximately(x, y));
                case "approxNotEqual": return ConstantValue.Bool(!Approximately(x, y));
                default: return null;
            }
        }

        // C# int semantics as used by OperatorUtility: unchecked wrap-around for + - *,
        // truncating division; division/modulo by zero (and MinValue/-1) throw, so no value is produced.
        static ConstantValue Integer(string operation, int x, int y)
        {
            unchecked
            {
                switch (operation)
                {
                    case "add": return ConstantValue.Int(x + y);
                    case "subtract": return ConstantValue.Int(x - y);
                    case "multiply": return ConstantValue.Int(x * y);
                    case "divide": return y == 0 || (x == int.MinValue && y == -1) ? null : ConstantValue.Int(x / y);
                    case "modulo": return y == 0 || (x == int.MinValue && y == -1) ? null : ConstantValue.Int(x % y);
                    case "less": return ConstantValue.Bool(x < y);
                    case "greater": return ConstantValue.Bool(x > y);
                    case "lessEqual": return ConstantValue.Bool(x <= y);
                    case "greaterEqual": return ConstantValue.Bool(x >= y);
                    case "approxEqual": return ConstantValue.Bool(x == y);
                    case "approxNotEqual": return ConstantValue.Bool(x != y);
                    default: return null;
                }
            }
        }

        // Marks the output that a constant condition (or a constant-null guard) can never take.
        public void ApplyBranches(GraphModel graph)
        {
            foreach (var node in graph.nodes)
            {
                if (node.branchCondition != null || node.guardInput != null) node.infeasibleControlOutput = null;
                if (node.branchCondition != null)
                {
                    var value = Input(node, node.branchCondition);
                    if (value?.kind == "bool") node.infeasibleControlOutput = value.boolean ? node.falseOutput : node.trueOutput;
                }
                if (node.guardInput != null && Input(node, node.guardInput)?.kind == "null") node.infeasibleControlOutput = node.guardNotNullOutput;
            }
        }
    }
}
