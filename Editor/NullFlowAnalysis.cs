using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // SG013: a member access whose target is constant null, or the result of Find/GetComponent
    // used on some path without a Null Check of the same cached value.
    public static class NullFlowAnalysis
    {
        public static List<Finding> Analyze(GraphModel graph, ValueFlowAnalysis values, ValueConsumers.Index consumersIndex = null, ControlFlowIndex control = null)
        {
            var result = new List<Finding>(); if (!graph.hasControlPorts) return result;
            var nodes = graph.nodes.ToDictionary(n => n.id);

            // Candidates: dereferences of a constant null or of a nullable output.
            List<Node> candidates = null;
            foreach (var dereference in graph.nodes.Where(n => n.dereferenceInput != null))
            {
                var connection = values.Connection(dereference.id, dereference.dereferenceInput);
                var literal = values.Input(dereference, dereference.dereferenceInput);
                if (connection == null && dereference.nullMeansSelf) continue; // Only an unconnected default means self.
                Node source = connection == null ? null : nodes[connection.source];
                bool knownNull = literal?.kind == "null";
                bool maybeNull = source != null && source.nullableOutput == connection.sourcePort;
                if (!knownNull && !maybeNull) continue;
                (candidates = candidates ?? new List<Node>()).Add(dereference);
            }
            if (candidates == null) return result;

            control = control ?? new ControlFlowIndex(graph); consumersIndex = consumersIndex ?? new ValueConsumers.Index(graph);
            var flow = control.Compile(); int count = flow.ports.Length;
            foreach (var dereference in candidates)
            {
                var connection = values.Connection(dereference.id, dereference.dereferenceInput);
                Node source = connection == null ? null : nodes[connection.source];
                bool knownNull = values.Input(dereference, dereference.dereferenceInput)?.kind == "null";
                var consumerKeys = new HashSet<string>(dereference.controlInputs.Select(p => ControlFlowIndex.In(dereference.id, p)));
                if (dereference.valueOutput != null) consumerKeys.UnionWith(consumersIndex.Find(dereference.id, dereference.valueOutput));
                var consumer = new bool[count];
                foreach (var consumerKey in consumerKeys) if (flow.index.TryGetValue(consumerKey, out var consumerIndex)) consumer[consumerIndex] = true;

                // State = port x (source executed and cached the value) x (same value passed a Null Check).
                // Encoded as port*4 + cached*2 + guarded. Unknown actions invalidate the guard.
                var previous = new int[count * 4]; for (int i = 0; i < previous.Length; i++) previous[i] = -2; // -2 unseen, -1 root
                var queue = new Queue<int>();
                foreach (var root in flow.roots) { int s = root * 4; if (previous[s] != -2) continue; previous[s] = -1; queue.Enqueue(s); }
                int failed = -1;
                while (queue.Count > 0)
                {
                    int state = queue.Dequeue(); int port = state >> 2; bool cached = (state & 2) != 0, guarded = (state & 1) != 0;
                    if (consumer[port] && !guarded) { failed = state; break; }
                    var owner = nodes[flow.owner[port]];
                    foreach (var next in flow.next[port])
                    {
                        bool c = cached, g = guarded;
                        bool internalEdge = flow.isInput[port] && flow.owner[next] == owner.id;
                        if (internalEdge)
                        {
                            if (owner.unknownEffects) g = false;
                            if (source != null && owner.id == source.id) { c = true; g = false; }
                            if (owner.guardInput != null && flow.ports[next] == ControlFlowIndex.Out(owner.id, owner.guardNotNullOutput))
                            {
                                var check = values.Connection(owner.id, owner.guardInput);
                                if (check != null && connection != null && check.source == connection.source && check.sourcePort == connection.sourcePort && c) g = true;
                            }
                        }
                        int key = next * 4 + (c ? 2 : 0) + (g ? 1 : 0); if (previous[key] != -2) continue;
                        previous[key] = state; queue.Enqueue(key);
                    }
                }
                if (failed < 0) continue;

                var witness = new List<string>(); for (int p = failed; p >= 0; p = previous[p]) witness.Add(flow.owner[p >> 2]); witness.Reverse();
                var finding = SemanticRules.Finding(graph, "SG013", "Warning",
                    knownNull ? "This member target is constant null on a reachable path. Supply a valid object or guard the access." :
                    "This Find/GetComponent result may be null, and an execution path reaches a member access without a valid same-value Null Check. Cache the result, check Not Null, then use that checked value. Dynamic aliases and object lifetime need manual review.",
                    source == null ? new[] { dereference.id } : new[] { source.id, dereference.id });
                finding.evidenceKind = "null-path"; finding.evidenceNodeIds = witness.Where((id, i) => i == 0 || witness[i - 1] != id).ToList(); result.Add(finding);
            }
            return result;
        }
    }
}
