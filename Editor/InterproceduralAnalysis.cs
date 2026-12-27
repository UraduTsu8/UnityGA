using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
namespace ThesisAnalyzer
{
    // Finite instance expansion. Control calls/returns become ordinary port edges;
    // boundary value forwarding resolves to the actual lazy producer, without evaluating Flow.
    public sealed class InterproceduralAnalysis
    {
        sealed class Origin {public GraphModel graph;public Node node;}
        sealed class Endpoint {public string node,port;}
        readonly GraphModel[] models;
        readonly Dictionary<string,GraphModel> byPath;
        readonly Dictionary<string,Origin> origins=new Dictionary<string,Origin>();
        readonly Dictionary<string,Node> copies=new Dictionary<string,Node>();
        readonly Dictionary<string,GraphModel> children=new Dictionary<string,GraphModel>();
        readonly Dictionary<string,Edge[]> incoming=new Dictionary<string,Edge[]>();
        readonly Dictionary<string,Endpoint> resolved=new Dictionary<string,Endpoint>();
        readonly List<string> notes=new List<string>();
        readonly GraphModel flat;
        bool incomplete;
        int synthetic;
        static string Id(GraphModel g,string id){return g.path.Length+":"+g.path+id;}
        static string Port(string id,string port){return ValueFlowAnalysis.Key(id,port);}
        // Graph variables are isolated per graph instance; Flow variables follow the synchronous flow;
        // Object variables of the own GameObject are shared by every graph of the asset tree.
        static string Variable(GraphModel g,string scope,string name)
        {
            if(scope=="flow")return "flow:"+name;
            if(scope=="object")return "object:self:"+name;
            return "graph:"+g.path.Length+":"+g.path+":"+name;
        }
        static string Prefix(string scope){return scope=="flow"?"Flow/":scope=="object"?"Object/":"Graph/";}
        static readonly FieldInfo[] NodeFields=typeof(Node).GetFields();
        static Node Copy(Node n)
        {
            var copy=new Node();
            foreach(var field in NodeFields)
            {
                var value=field.GetValue(n);
                if(value is IList list){var cloned=(IList)Activator.CreateInstance(value.GetType());foreach(var item in list)cloned.Add(item);value=cloned;}
                field.SetValue(copy,value);
            }
            return copy;
        }
        void Track(string scope,string key)
        {
            // Object variables are declared on the Variables component, which an asset cannot see:
            // they are always treated as possibly initialized (no SG008), but writes are tracked (SG009).
            if(scope=="object" && !flat.initializedVariables.Contains(key))flat.initializedVariables.Add(key);
        }
        InterproceduralAnalysis(GraphModel[] graphs)
        {
            models=graphs;byPath=graphs.ToDictionary(g=>g.path);
            flat=new GraphModel{path=graphs[0].assetPath,assetPath=graphs[0].assetPath,hasControlPorts=true,variableOrderSupported=graphs.All(g=>g.variableOrderSupported)};
            foreach(var g in graphs)
            {
                flat.initializedVariables.AddRange(g.initializedVariables.Select(v=>Variable(g,"graph",v)));
                foreach(var n in g.nodes)
                {
                    string id=Id(g,n.id);var c=Copy(n);c.id=id;origins[id]=new Origin{graph=g,node=n};copies[id]=c;flat.nodes.Add(c);
                    c.variableDisplayName=Prefix(n.variableScope)+(n.readsVariable??n.writesVariable);
                    if(n.readsVariable!=null){c.readsVariable=Variable(g,n.variableScope,n.readsVariable);Track(n.variableScope,c.readsVariable);}
                    if(n.writesVariable!=null){c.writesVariable=Variable(g,n.variableScope,n.writesVariable);Track(n.variableScope,c.writesVariable);}
                }
                foreach(var group in g.edges.Where(e=>e.data).GroupBy(e=>Port(Id(g,e.target),e.targetPort)))incoming[group.Key]=group.ToArray();
                if(g.parentGraphPath!=null && byPath.TryGetValue(g.parentGraphPath,out var parent))children[Id(parent,g.parentNodeId)]=g;
            }
            foreach(var g in graphs)
                foreach(var e in g.edges.Where(e=>!e.data))flat.edges.Add(new Edge{source=Id(g,e.source),target=Id(g,e.target),sourcePort=e.sourcePort,targetPort=e.targetPort});
            foreach(var pair in children)ConnectControl(pair.Key,pair.Value);
            foreach(var g in graphs)
                foreach(var e in g.edges.Where(e=>e.data))
                {
                    string target=Id(g,e.target);
                    // Boundary consumers are demand-driven: their incoming values are resolved
                    // only when an actual value output ultimately feeds an ordinary consumer.
                    if(children.ContainsKey(target) || (g.parentGraphPath!=null && copies[target].boundaryRole=="output"))continue;
                    var source=Resolve(g,e.source,e.sourcePort,new HashSet<string>());
                    flat.edges.Add(new Edge{source=source.node,sourcePort=source.port,target=target,targetPort=e.targetPort,data=true});
                }
            var constants=new ValueFlowAnalysis(flat);
            foreach(var pair in copies.Where(p=>p.Value.readsVariableUnit||p.Value.writesVariableUnit))
            {
                var node=pair.Value;var name=constants.Input(node,node.variableNamePort);
                if(name?.kind!="string" || string.IsNullOrEmpty(name.text))
                {flat.variableOrderSupported=false;notes.Add("A variable name remains dynamic after boundary forwarding; variable-effect checks are skipped.");continue;}
                var origin=origins[pair.Key];string key=Variable(origin.graph,node.variableScope,name.text);
                if(node.readsVariableUnit)node.readsVariable=key;
                if(node.writesVariableUnit)node.writesVariable=key;
                Track(node.variableScope,key);
                node.variableDisplayName=Prefix(node.variableScope)+name.text;
            }
            // A container without an extracted body retains fallback control/value semantics and
            // becomes a local barrier for variable effects (0.17; earlier versions skipped the whole tree).
            foreach(var g in graphs)foreach(var n in g.nodes)
                if(n.subgraphCall && !children.ContainsKey(Id(g,n.id)))
                {copies[Id(g,n.id)].unknownEffects=true;notes.Add("An unexpanded Subgraph keeps conservative control/value behavior and is a barrier for SG008/SG009.");}
        }
        static string Fresh(List<string> ports,string label){while(ports.Contains(label))label+="_";ports.Add(label);return label;}
        void ConnectControl(string id,GraphModel child)
        {
            var parent=copies[id];parent.entry=false;parent.unknownEffects=false;parent.transitions.Clear();parent.lazyOutputs.Clear();
            var input=child.nodes.FirstOrDefault(n=>n.boundaryRole=="input");
            // No nested GraphInput is an independent root; only the first receives parent control.
            foreach(var n in child.nodes.Where(n=>n.boundaryRole=="input"))copies[Id(child,n.id)].entry=false;
            if(input!=null)
            {
                var receiver=copies[Id(child,input.id)];
                foreach(var key in parent.controlInputs.ToArray().Where(receiver.controlOutputs.Contains))
                {
                    string send=Fresh(parent.controlOutputs,"$call:"+key),receive=Fresh(receiver.controlInputs,"$call:"+key);
                    parent.transitions.Add(new ControlTransition{input=key,output=send});receiver.transitions.Add(new ControlTransition{input=receive,output=key});
                    flat.edges.Add(new Edge{source=id,sourcePort=send,target=receiver.id,targetPort=receive});
                }
            }
            foreach(var output in child.nodes.Where(n=>n.boundaryRole=="output"))
            {
                var sender=copies[Id(child,output.id)];
                foreach(var key in output.controlInputs.Where(parent.controlOutputs.Contains))
                {
                    string send=Fresh(sender.controlOutputs,"$return:"+key),receive=Fresh(parent.controlInputs,"$return:"+key);
                    // GraphOutput.isControlRoot is an editor relation approximation, not an event.
                    sender.entry=false;sender.transitions.Add(new ControlTransition{input=key,output=send});parent.transitions.Add(new ControlTransition{input=receive,output=key});
                    flat.edges.Add(new Edge{source=sender.id,sourcePort=send,target=id,targetPort=receive});
                }
            }
        }
        Endpoint Resolve(GraphModel graph,string nodeId,string port,HashSet<string> active)
        {
            string id=Id(graph,nodeId),key=Port(id,port);
            if(resolved.TryGetValue(key,out var cached))return cached;
            if(active.Count>=512 || !active.Add(key))
            {
                incomplete=true;notes.Add("Cyclic boundary value forwarding or forwarding depth limit (512) was cut to unknown; inspect the subgraph value links.");
                return Unknown(origins[id],null,null);
            }
            var n=origins[id].node;Endpoint value;
            if(n.boundaryRole=="input" && graph.parentGraphPath!=null && byPath.TryGetValue(graph.parentGraphPath,out var parent))
                value=ResolveInput(parent,graph.parentNodeId,port,active);
            else if(children.TryGetValue(id,out var child))
            {
                var output=child.nodes.FirstOrDefault(x=>x.boundaryRole=="output");
                value=output==null?Unknown(origins[id],null,"missing GraphOutput"):ResolveInput(child,output.id,port,active);
            }
            else value=new Endpoint{node=id,port=port};
            active.Remove(key);resolved[key]=value;return value;
        }
        Endpoint ResolveInput(GraphModel g,string id,string port,HashSet<string> active)
        {
            string full=Id(g,id);var origin=origins[full];
            if(incoming.TryGetValue(Port(full,port),out var links))
            {
                if(links.Length==1)return ConvertBoundary(origin,port,Resolve(g,links[0].source,links[0].sourcePort,active));
                incomplete=true;notes.Add("Ambiguous boundary input remains unknown.");return Unknown(origin,null,null);
            }
            var constant=origin.node.inputValues.FirstOrDefault(v=>v.port==port)?.value;
            // Unsupported defaults still count as supplied values, but remain unknown.
            bool supplied=origin.node.suppliedValueInputs.Contains(port) || constant!=null;
            return Unknown(origin,constant,supplied?null:"Required subgraph value input '"+port+"'");
        }
        Endpoint ConvertBoundary(Origin origin,string port,Endpoint source)
        {
            string expected=origin.node.valueInputTypes.FirstOrDefault(p=>p.port==port)?.type;
            string actual=copies[source.node].valueOutputTypes.FirstOrDefault(p=>p.port==source.port)?.type;
            if(expected==null || expected=="System.Object" || expected==actual)return source;
            // Keep dependency flow, but do not pretend a type conversion preserves constants
            // or null provenance. No arbitrary conversion/operator code is invoked.
            var endpoint=Unknown(origin,null,null);var proxy=copies[endpoint.node];
            proxy.valueRequirements.Add(new ValueRequirement{input="in",destination="value"});
            proxy.valueOutputTypes.Add(new ValuePortType{port="value",type=expected});
            flat.edges.Add(new Edge{source=source.node,sourcePort=source.port,target=proxy.id,targetPort="in",data=true});
            notes.Add("Boundary conversion to "+expected+" retains dependencies but its value is unknown.");return endpoint;
        }
        static string TypeOf(ConstantValue value)
        {
            switch(value.kind){case "float":return "System.Single";case "int":return "System.Int32";case "bool":return "System.Boolean";case "string":return "System.String";default:return "System.Object";}
        }
        Endpoint Unknown(Origin origin,ConstantValue value,string missing)
        {
            string id="$boundary-value:"+(synthetic++);
            while(copies.ContainsKey(id))id+="_";
            var n=new Node{id=id,type="Boundary value",valueOperation=value==null?null:"literal",valueOutput="value",literalValue=value};
            if(missing!=null)n.missingRequiredInputs.Add(missing);
            if(value!=null)n.valueOutputTypes.Add(new ValuePortType{port="value",type=TypeOf(value)});
            flat.nodes.Add(n);copies[id]=n;origins[id]=origin;
            return new Endpoint{node=id,port="value"};
        }
        FindingLocation Location(string id)
        {var o=origins[id];return new FindingLocation{graphPath=o.graph.path,assetPath=o.graph.assetPath,nodeId=o.node.id,label=(o.node.type??"Node").Split('.').Last()};}
        Finding Project(Finding f)
        {
            var ids=f.nodeIds.Where(origins.ContainsKey).Where(id=>!id.StartsWith("$boundary-value:")||f.rule=="SG005").Distinct().ToArray();
            if(ids.Length==0)return null;
            string path=origins[ids[0]].graph.path;
            f.graphPath=path;f.relatedLocations=ids.Select(Location).GroupBy(l=>l.graphPath+"/"+l.nodeId).Select(g=>g.First()).ToList();
            f.nodeIds=f.relatedLocations.Where(l=>l.graphPath==path).Select(l=>l.nodeId).Distinct().ToList();
            f.crossGraphEvidence=f.evidenceNodeIds.Where(origins.ContainsKey).Select(Location).ToList();
            f.evidenceNodeIds=f.crossGraphEvidence.Where(l=>l.graphPath==path).Select(l=>l.nodeId).ToList();
            // Encoded port keys belong to the private expanded model, not a Unity graph.
            f.evidencePorts.Clear();f.evidenceEdges.Clear();
            return f;
        }
        public static void Analyze(AnalysisReport report)
        {
            report.findings.Clear();
            var analyses=report.graphs.GroupBy(g=>g.assetPath).Select(group=>new InterproceduralAnalysis(group.ToArray())).ToArray();
            foreach(var analysis in analyses)
            {
                if(!report.complete || analysis.incomplete)analysis.flat.variableOrderSupported=false;
                foreach(var finding in StructuralAnalyzer.Analyze(analysis.flat))
                {var projected=analysis.Project(finding);if(projected!=null)report.findings.Add(projected);}
                if(analysis.incomplete)report.complete=false;
                foreach(var note in analysis.notes.Distinct())report.coverageNotes.Add(analysis.flat.path+": "+note);
                if(!analysis.flat.variableOrderSupported)report.coverageNotes.Add(analysis.flat.path+": SG008/SG009 skipped across this asset tree because variable names or extraction are incomplete.");
                if(analysis.models.Length>1)report.coverageNotes.Add(analysis.flat.path+": Instance-expanded control/value analysis. Graph variables are isolated per instance; Flow variables follow the same synchronous flow; Object variables of the own GameObject are shared. Lifecycle ordering, arbitrary calls and recursive expansion are not proved.");
            }
            foreach(var finding in CustomEventAnalysis.Analyze(analyses.Select(a=>a.flat)))
            {
                var analysis=analyses.First(a=>a.flat.path==finding.graphPath);
                var projected=analysis.Project(finding);if(projected!=null)report.findings.Add(projected);
            }
            foreach(var analysis in analyses)foreach(var note in analysis.flat.semanticNotes.Distinct())report.coverageNotes.Add(analysis.flat.path+": "+note);
        }
    }
}
