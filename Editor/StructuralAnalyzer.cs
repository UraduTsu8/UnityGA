using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // Pure C#: no Unity API. Both graph algorithms use iterative traversal.
    public static class StructuralAnalyzer
    {
        public static List<Finding> Analyze(GraphModel graph)
        {
            var values = new ValueFlowAnalysis(graph);
            values.ApplyBranches(graph);
            var nodes = graph.nodes.ToDictionary(n => n.id);
            var control = Map(nodes.Keys);
            var data = Map(nodes.Keys);
            var reverseData = Map(nodes.Keys);
            foreach (var edge in graph.edges)
            {
                if (!nodes.ContainsKey(edge.source) || !nodes.ContainsKey(edge.target))
                    throw new ArgumentException("Edge endpoint absent from graph: " + graph.path);
                if (edge.data)
                {
                    data[edge.source].Add(edge.target);
                    reverseData[edge.target].Add(edge.source);
                }
                else control[edge.source].Add(edge.target);
            }
            // 0.17: one value-consumer index and one pruned control index are shared by all rules.
            var consumers = new ValueConsumers.Index(graph);
            // Structural reachability stays separate from constant-pruned semantic reachability.
            var reachable = graph.hasControlPorts ? PortReachability.Compute(graph) : Walk(graph.nodes.Where(n => n.entry).Select(n => n.id), control);
            // External graph outputs are possible consumers; include them conservatively.
            var live = Walk(reachable.Concat(graph.nodes.Where(n => n.boundary).Select(n => n.id)), reverseData);
            var effectiveFlow = graph.hasControlPorts ? new ControlFlowIndex(graph) : null;
            var effectivePorts = effectiveFlow?.Paths(effectiveFlow.roots);
            var effective = effectivePorts != null ? new HashSet<string>(effectivePorts.Keys.Select(k => effectiveFlow.owners[k])) : reachable;
            var effectiveLive = Walk(effective.Concat(graph.nodes.Where(n=>n.boundary).Select(n=>n.id)),reverseData);
            var result = new List<Finding>();
            foreach (var node in graph.nodes.OrderBy(n => n.id, StringComparer.Ordinal))
            {
                bool lazyUse = node.executable && !reachable.Contains(node.id) && effectivePorts != null && node.lazyOutputs.Any(output=>consumers.Find(node.id,output).Any(effectivePorts.ContainsKey));
                if (node.executable && !lazyUse && !node.entry && !node.boundary && !reachable.Contains(node.id))
                    result.Add(Make(graph, "SG001", "Warning", new [] {node.id},
                        "No structural control path from any recognized entry. Check intended activation; this is not proof of a runtime bug."));
                else if (!node.executable && !node.entry && !node.boundary && !live.Contains(node.id))
                    result.Add(Make(graph, "SG002", "Info", new [] {node.id},
                        "Value node has no dependency path to a potentially active consumer. It may be unused or intentionally kept for later."));
            }
            // Only pure value nodes: control-produced/cached values are excluded.
            var pure = new HashSet<string>(graph.nodes.Where(n => !n.executable && !n.entry && !n.boundary).Select(n => n.id));
            var pureData = Map(pure);
            foreach (var id in pure)
                foreach (var next in data[id])
                    if (pure.Contains(next)) pureData[id].Add(next);
            foreach (var component in Components(pureData))
                if (component.Count > 1 || pureData[component[0]].Contains(component[0]))
                    result.Add(Make(graph, "SG003", "Warning", component,
                        "Cyclic value dependency candidate. Inspect lazy evaluation, caching and custom-unit semantics before classifying as a defect."));
            result.AddRange(ExtendedRules.Analyze(graph,effective,effectiveLive,values));
            result.AddRange(SemanticRules.Analyze(graph,values,effective,effectiveLive));
            result.AddRange(NullFlowAnalysis.Analyze(graph,values,consumers,effectiveFlow));
            result.AddRange(HotContextAnalysis.Analyze(graph,consumers,effectiveFlow));
            result.AddRange(VariableOrderAnalysis.Analyze(graph));
            result.AddRange(RedundantAssignmentAnalysis.Analyze(graph,effective));
            var redundant = new HashSet<string>(result.Where(f => f.rule == "SG009").Select(f => f.nodeIds[0]));
            foreach(var finding in BranchDeadStoreAnalysis.Analyze(graph,effective,effectiveFlow))
                if(!redundant.Contains(finding.nodeIds[0]))result.Add(finding);
            return result;
        }
        static Finding Make(GraphModel graph, string rule, string severity, IEnumerable<string> ids, string message)
        {
            return new Finding {rule=rule, severity=severity, graphPath=graph.path,
                nodeIds=ids.OrderBy(x => x, StringComparer.Ordinal).ToList(), message=message};
        }
        static Dictionary<string, List<string>> Map(IEnumerable<string> ids)
        {
            return ids.ToDictionary(id => id, id => new List<string>());
        }
        static HashSet<string> Walk(IEnumerable<string> seeds, Dictionary<string, List<string>> edges)
        {
            var visited = new HashSet<string>();
            var pending = new Stack<string>(seeds);
            while (pending.Count > 0)
            {
                var id = pending.Pop();
                if (!visited.Add(id)) continue;
                foreach (var next in edges[id]) if (!visited.Contains(next)) pending.Push(next);
            }
            return visited;
        }
        // Iterative Kosaraju: O(V+E), no recursion-depth dependence.
        internal static List<List<string>> Components(Dictionary<string, List<string>> edges)
        {
            var seen = new HashSet<string>();
            var order = new List<string>();
            foreach (var start in edges.Keys)
            {
                if (seen.Contains(start)) continue;
                var stack = new Stack<KeyValuePair<string,bool>>();
                stack.Push(new KeyValuePair<string,bool>(start,false));
                while (stack.Count > 0)
                {
                    var frame=stack.Pop();
                    if (frame.Value) {order.Add(frame.Key); continue;}
                    if (!seen.Add(frame.Key)) continue;
                    stack.Push(new KeyValuePair<string,bool>(frame.Key,true));
                    foreach (var next in edges[frame.Key])
                        if (!seen.Contains(next)) stack.Push(new KeyValuePair<string,bool>(next,false));
                }
            }
            var reverse=Map(edges.Keys);
            foreach(var pair in edges) foreach(var target in pair.Value) reverse[target].Add(pair.Key);
            seen.Clear();
            var result=new List<List<string>>();
            for(var i=order.Count-1;i>=0;i--)
            {
                if(seen.Contains(order[i])) continue;
                var component=new List<string>();
                var pending=new Stack<string>(); pending.Push(order[i]);
                while(pending.Count>0)
                {
                    var id=pending.Pop(); if(!seen.Add(id)) continue;
                    component.Add(id);
                    foreach(var next in reverse[id]) if(!seen.Contains(next)) pending.Push(next);
                }
                result.Add(component);
            }
            return result;
        }
    }
}
