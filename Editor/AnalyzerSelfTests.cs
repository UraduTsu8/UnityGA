using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ThesisAnalyzer
{
    public static class AnalyzerSelfTests
    {
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Run Core Self Tests",false,150)]
        public static void Run()
        {
            var passed=0;
            Action<bool,string> check=(ok,name)=>{if(!ok) throw new Exception("FAILED: "+name); passed++;};
            var g=new GraphModel {path="test"};
            g.nodes.Add(new Node {id="event",entry=true,executable=true});
            g.nodes.Add(new Node {id="step",executable=true});
            g.edges.Add(new Edge {source="event",target="step"});
            check(StructuralAnalyzer.Analyze(g).Count==0,"connected control");
            g.nodes.Add(new Node {id="dead",executable=true});
            check(StructuralAnalyzer.Analyze(g).Single().rule=="SG001","unreachable action");
            g.nodes.Add(new Node {id="event2",entry=true,executable=true});
            g.edges.Add(new Edge {source="event2",target="dead"});
            check(StructuralAnalyzer.Analyze(g).Count==0,"multiple event entries");
            g.nodes.Add(new Node {id="a"}); g.nodes.Add(new Node {id="b"});
            g.edges.Add(new Edge {source="a",target="b",data=true});
            check(StructuralAnalyzer.Analyze(g).Count(f=>f.rule=="SG002")==2,"unused chain");
            g.edges.Add(new Edge {source="b",target="step",data=true});
            check(StructuralAnalyzer.Analyze(g).Count==0,"transitive value liveness");
            g.edges.Add(new Edge {source="b",target="a",data=true});
            check(StructuralAnalyzer.Analyze(g).Single().nodeIds.Count==2,"value SCC");
            g.nodes.First(n=>n.id=="a").executable=true;
            check(!StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG003"),"exclude control-cached values");
            var self=new GraphModel {path="self"}; self.nodes.Add(new Node {id="a"});
            self.edges.Add(new Edge {source="a",target="a",data=true});
            check(StructuralAnalyzer.Analyze(self).Count(f=>f.rule=="SG003")==1,"self-loop");
            check(StructuralAnalyzer.Analyze(new GraphModel()).Count==0,"empty graph");
            var output=new GraphModel(); output.nodes.Add(new Node{id="o",boundary=true}); output.nodes.Add(new Node{id="v"});
            output.edges.Add(new Edge{source="v",target="o",data=true});
            check(StructuralAnalyzer.Analyze(output).Count==0,"external value output remains live");
            var big=new GraphModel(); big.nodes.Add(new Node{id="0",entry=true,executable=true});
            for(var i=1;i<20000;i++) {big.nodes.Add(new Node{id=i.ToString(),executable=true});big.edges.Add(new Edge{source=(i-1).ToString(),target=i.ToString()});}
            check(StructuralAnalyzer.Analyze(big).Count==0,"20000-node control chain without stack overflow");
            var invalid=new GraphModel(); invalid.nodes.Add(new Node{id="a"}); invalid.edges.Add(new Edge{source="a",target="missing"});
            var rejected=false; try{StructuralAnalyzer.Analyze(invalid);}catch(ArgumentException){rejected=true;}
            check(rejected,"invalid endpoint rejected");
            passed += PortReachabilityTests.Run();
            Debug.Log("Thesis Analyzer: "+passed+" core self tests passed.");
            EditorUtility.DisplayDialog("Core self tests",passed+" passed. Unity integration and empirical evaluation are separate checks.","OK");
        }
    }
}
