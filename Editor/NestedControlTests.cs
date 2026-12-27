using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace ThesisAnalyzer
{
    public static class NestedControlTests
    {
        static Node N(GraphModel g,string id,string input=null,string output=null,bool entry=false,bool boundary=false,string role=null)
        {var n=new Node{id=id,entry=entry,boundary=boundary,boundaryRole=role,executable=true};if(input!=null)n.controlInputs.Add(input);if(output!=null)n.controlOutputs.Add(output);if(input!=null&&output!=null)n.transitions.Add(new ControlTransition{input=input,output=output});g.nodes.Add(n);return n;}
        static void Link(GraphModel g,string a,string ap,string b,string bp){g.edges.Add(new Edge{source=a,sourcePort=ap,target=b,targetPort=bp});}
        static AnalysisReport Build()
        {
            var r=new AnalysisReport();var root=new GraphModel{path="root",assetPath="root",hasControlPorts=true};var child=new GraphModel{path="root/sub",assetPath="root",parentGraphPath="root",parentNodeId="sub",hasControlPorts=true};r.graphs.Add(root);r.graphs.Add(child);
            N(root,"event",output:"go",entry:true);N(root,"sub","enter","exit",true,true);N(root,"after","in","out");Link(root,"event","go","sub","enter");Link(root,"sub","exit","after","in");
            N(child,"input",output:"enter",entry:true,boundary:true,role:"input");N(child,"work","in","out");N(child,"output",input:"exit",boundary:true,role:"output");Link(child,"input","enter","work","in");Link(child,"work","out","output","exit");return r;
        }
        static bool Dead(AnalysisReport r,string path,string id){InterproceduralAnalysis.Analyze(r);return r.findings.Any(f=>f.rule=="SG001"&&f.graphPath==path&&f.nodeIds.Contains(id));}
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Run Nested Control Tests",false,155)]
        public static void Run()
        {
            int passed=0;Action<bool,string> check=(ok,label)=>{if(!ok)throw new Exception(label);passed++;};
            var r=Build();check(!Dead(r,"root/sub","work"),"called child reached");check(!Dead(r,"root","after"),"actual return reaches parent");
            r.graphs[0].edges.RemoveAt(0);check(Dead(r,"root/sub","work"),"uncalled GraphInput does not activate body");check(Dead(r,"root","after"),"uncalled container is not a root");
            r=Build();r.graphs[1].edges.RemoveAt(1);check(Dead(r,"root","after"),"no invented return when child cannot reach output");check(!Dead(r,"root/sub","work"),"body active even without return");
            var child=r.graphs[1];N(child,"nestedEvent",output:"go",entry:true);Link(child,"nestedEvent","go","output","exit");r.graphs[0].edges.RemoveAt(0);check(!Dead(r,"root","after"),"nested independent event can return into parent");check(Dead(r,"root/sub","work"),"event does not activate unrelated input branch");
            r=Build();child=r.graphs[1];var input=child.nodes[0];input.controlOutputs.Add("other");N(child,"otherWork","in","out");Link(child,"input","other","otherWork","in");r.graphs[0].nodes[1].controlInputs.Add("other");check(Dead(r,"root/sub","otherWork"),"different input ports remain isolated");
            var parent=r.graphs[0];N(parent,"second","enter","exit",true,true);var second=new GraphModel{path="root/second",assetPath="root",parentGraphPath="root",parentNodeId="second",hasControlPorts=true};r.graphs.Add(second);N(second,"input",output:"enter",entry:true,boundary:true,role:"input");N(second,"work","in","out");Link(second,"input","enter","work","in");check(Dead(r,"root/second","work")&&!Dead(r,"root/sub","work"),"same GUID in different instances is isolated");
            r=Build();r.findings.Add(new Finding{rule="SG001",graphPath="root/sub",nodeIds=new System.Collections.Generic.List<string>{"work"}});InterproceduralAnalysis.Analyze(r);check(!r.findings.Any(f=>f.rule=="SG001"),"stale diagnostics replaced on reanalysis");
            r.graphs[0].edges.Clear();var work=r.graphs[1].nodes.First(n=>n.id=="work");work.lazyOutputs.Add("value");check(Dead(r,"root/sub","work"),"unused lazy output does not imply execution");
            r=Build();child=r.graphs[1];child.edges.RemoveAt(1);N(child,"secondOutput",input:"exit",boundary:true,role:"output");Link(child,"work","out","secondOutput","exit");check(!Dead(r,"root","after"),"all GraphOutput units can return control");
            Debug.Log("Nested control tests: "+passed+" passed.");
        }
    }
}
