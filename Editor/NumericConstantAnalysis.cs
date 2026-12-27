using System;
using System.Collections.Generic;
using System.Linq;
namespace ThesisAnalyzer
{
    // A finite-constant / unknown domain. Never invokes Unity Flow or arbitrary node code.
    public static class NumericConstantAnalysis
    {
        static string Key(string node,string port){return node.Length+":"+node+":"+port;}
        static bool Finite(float value){return !float.IsNaN(value)&&!float.IsInfinity(value);}
        public static HashSet<string> ZeroDivisors(GraphModel graph)
        {
            var nodes=graph.nodes.ToDictionary(n=>n.id);
            var incoming=graph.edges.Where(e=>e.data).GroupBy(e=>Key(e.target,e.targetPort??""))
                .ToDictionary(g=>g.Key,g=>g.ToArray());
            var users=graph.edges.Where(e=>e.data).GroupBy(e=>e.source).ToDictionary(g=>g.Key,g=>g.Select(e=>e.target).Distinct().ToArray());
            var known=new Dictionary<string,float>();var zeros=new HashSet<string>();
            var queue=new Queue<Node>(graph.nodes.Where(n=>n.numericOperation!=null));
            var queued=new HashSet<string>(queue.Select(n=>n.id));
            while(queue.Count>0)
            {
                var node=queue.Dequeue();queued.Remove(node.id);
                if(known.ContainsKey(node.id))continue;
                float value;
                if(node.numericOperation=="literal")value=node.numericLiteral;
                else
                {
                    if(node.numericInputs.Count!=2)continue;
                    float a,b;
                    var haveA=Input(node,node.numericInputs[0],nodes,incoming,known,out a);
                    var haveB=Input(node,node.numericInputs[1],nodes,incoming,known,out b);
                    if(node.numericOperation=="divide" && haveB && b==0f)zeros.Add(node.id);
                    if(!haveA || !haveB)continue;
                    switch(node.numericOperation)
                    {
                        case "subtract":value=a-b;break;
                        case "multiply":value=a*b;break;
                        case "divide":if(b==0f)continue;value=a/b;break;
                        default:continue;
                    }
                }
                if(!Finite(value))continue;
                known[node.id]=value;
                if(users.TryGetValue(node.id,out var targets))foreach(var id in targets)
                    if(nodes.TryGetValue(id,out var target) && target.numericOperation!=null && queued.Add(id))queue.Enqueue(target);
            }
            return zeros;
        }
        // Called only for a divisor already proven zero by this pass. The numerator is excluded.
        public static void AddEvidence(GraphModel graph,Node division,Finding finding)
        {
            if(division.numericOperation!="divide" || division.numericInputs.Count!=2)return;
            var nodes=graph.nodes.ToDictionary(n=>n.id);
            var incoming=graph.edges.Where(e=>e.data).GroupBy(e=>Key(e.target,e.targetPort??""))
                .ToDictionary(g=>g.Key,g=>g.ToArray());
            var pending=new Stack<string>();
            pending.Push(Key(division.id,division.numericInputs[1].port));
            var visited=new HashSet<string>();var included=new HashSet<string>{division.id};
            finding.evidenceKind="constant-expression";
            finding.evidenceNodeIds.Add(division.id);
            while(pending.Count>0)
            {
                var input=pending.Pop();if(!visited.Add(input) || !incoming.TryGetValue(input,out var links) || links.Length!=1)continue;
                var edge=links[0];
                if(!nodes.TryGetValue(edge.source,out var source) || source.numericOperation==null || source.numericOutput!=edge.sourcePort)continue;
                finding.evidenceEdges.Add(new Edge{source=edge.source,target=edge.target,sourcePort=edge.sourcePort,targetPort=edge.targetPort,data=true});
                if(!included.Add(source.id))continue;
                finding.evidenceNodeIds.Add(source.id);
                foreach(var required in source.numericInputs)pending.Push(Key(source.id,required.port));
            }
        }
        static bool Input(Node node,NumericInput input,Dictionary<string,Node> nodes,
            Dictionary<string,Edge[]> incoming,Dictionary<string,float> known,out float value)
        {
            value=0;
            if(incoming.TryGetValue(Key(node.id,input.port),out var links))
            {
                if(links.Length!=1)return false;
                var edge=links[0];
                return nodes.TryGetValue(edge.source,out var source) && source.numericOutput==edge.sourcePort
                    && known.TryGetValue(edge.source,out value);
            }
            value=input.constant;return input.hasConstant && Finite(value);
        }
    }
}
