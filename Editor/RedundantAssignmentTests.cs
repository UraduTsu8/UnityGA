using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace ThesisAnalyzer
{
    public static class RedundantAssignmentTests
    {
        static Node Setter(string id,string variable)
        {
            var n=new Node{id=id,writesVariable=variable,executable=true};
            n.controlInputs.Add("assign");n.controlOutputs.Add("assigned");n.transitions.Add(new ControlTransition{input="assign",output="assigned"});return n;
        }
        static GraphModel Make()
        {
            var g=new GraphModel{path="test",hasControlPorts=true,variableOrderSupported=true};
            g.nodes.Add(Setter("a","score"));g.nodes.Add(Setter("b","score"));
            g.edges.Add(new Edge{source="a",sourcePort="assigned",target="b",targetPort="assign"});return g;
        }
        static List<Finding> Analyze(GraphModel g){return RedundantAssignmentAnalysis.Analyze(g,new HashSet<string>{"a","b","c"});}
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Run Redundant Assignment Tests",false,157)]
        public static void Run()
        {
            int passed=0;Action<bool,string> check=(ok,name)=>{if(!ok)throw new Exception(name);passed++;};
            var g=Make();var f=Analyze(g).Single();
            check(f.nodeIds.SequenceEqual(new[]{"a","b"}) && f.severity=="Info","direct overwrite is one optimization candidate");
            check(f.evidenceKind=="assignment-chain" && f.evidenceNodeIds.SequenceEqual(new[]{"a","b"}),"chain evidence");
            g.nodes[1].writesVariable="other";
            check(Analyze(g).Count==0,"different variable not overwrite");
            g.nodes.Add(Setter("c","score"));g.edges.Add(new Edge{source="b",sourcePort="assigned",target="c",targetPort="assign"});
            check(Analyze(g).Single().evidenceNodeIds.SequenceEqual(new[]{"a","b","c"}),"intermediate unrelated assignment");
            g=Make();g.nodes.Add(new Node{id="read",readsVariable="score"});g.edges.Add(new Edge{source="read",target="b",data=true});
            check(Analyze(g).Count==0,"read in replacement value preserves first write");
            g=Make();g.edges.Add(new Edge{source="a",target="b",data=true});
            check(Analyze(g).Count==0,"cached assignment output is used");
            g=Make();g.nodes.Add(Setter("c","other"));g.edges.Add(new Edge{source="a",sourcePort="assigned",target="c",targetPort="assign"});
            check(Analyze(g).Count==0,"ambiguous successor stops proof");
            g=Make();g.variableOrderSupported=false;
            check(Analyze(g).Count==0,"unsupported context skipped");
            g=Make();
            check(RedundantAssignmentAnalysis.Analyze(g,new HashSet<string>()).Count==0,"unreachable assignments excluded");
            g.edges[0].targetPort="other";
            check(Analyze(g).Count==0,"exact control port required");
            g=Make();g.nodes.Add(new Node{id="read",readsVariable="score"});g.nodes.Add(new Node{id="sum"});
            g.edges.Add(new Edge{source="read",target="sum",data=true});g.edges.Add(new Edge{source="sum",target="b",data=true});
            check(Analyze(g).Count==0,"transitive value dependency preserves first write");
            g=Make();g.nodes[1].writesVariable="other";g.edges.Add(new Edge{source="b",sourcePort="assigned",target="a",targetPort="assign"});
            check(Analyze(g).Count==0,"revisiting an assignment terminates conservative search");
            Debug.Log("Redundant assignment tests: "+passed+" passed.");
        }
    }
}
