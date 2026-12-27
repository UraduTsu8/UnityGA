using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;
namespace ThesisAnalyzer
{
    public static class ExtendedRuleTests
    {
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Run Extended Rule Tests",false,153)]
        public static void Run()
        {
            int passed=0;
            Action<bool,string> check=(ok,label)=>{if(!ok)throw new Exception(label);passed++;};
            var g=new GraphModel{path="test",hasControlPorts=true};
            var e=new Node{id="event",entry=true,executable=true};e.controlOutputs.Add("go");g.nodes.Add(e);
            var a=new Node{id="a",executable=true};a.controlInputs.Add("in");a.controlOutputs.Add("out");a.transitions.Add(new ControlTransition{input="in",output="out"});g.nodes.Add(a);
            g.edges.Add(new Edge{source="event",sourcePort="go",target="a",targetPort="in"});
            g.edges.Add(new Edge{source="a",sourcePort="out",target="a",targetPort="in"});
            check(StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG004"),"reachable control cycle");
            g.edges.RemoveAt(0);
            check(!StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG004"),"unreachable cycle is not active");
            g.edges.Insert(0,new Edge{source="event",sourcePort="go",target="a",targetPort="in"});
            a.transitions.Clear();a.controlInputs.Add("other");a.transitions.Add(new ControlTransition{input="other",output="out"});
            check(!StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG004"),"different input does not create a port cycle");
            a.missingRequiredInputs.Add("condition");
            check(StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG005"),"missing active input");
            a.missingRequiredInputs.Clear();
            check(!StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG005"),"connected/default input accepted");
            var v=new Node{id="divide",zeroDivisor=true};g.nodes.Add(v);
            check(!StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG006"),"unused division not classified as active");
            g.edges.Add(new Edge{source="divide",target="a",data=true});
            check(StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG006"),"used zero divisor");
            v.zeroDivisor=false;
            check(!StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG006"),"nonzero divisor accepted");
            g.nodes.Add(new Node{id="sub",boundary=true,missingSubgraph=true});
            check(StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG007"),"missing subgraph");
            Debug.Log("Extended rule tests: "+passed+" passed.");
        }
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Validate Rule Demo Suite",false,170)]
        public static void ValidateDemos()
        {
            // Round-trip through the real Visual Scripting serializer before extraction. No Flow invoked.
            string[] expected={"","SG001","","SG002","SG003","SG001","SG001","","SG004","","SG005","","SG006","","SG006","SG002","SG007","","SG001","","","","","SG001","SG008","","SG008","","SG008","","SG006","","SG009",""};
            for(int i=0;i<34;i++)
            {
                var asset=DemoBuilder.Build(i);
                try
                {
                    asset.graph=asset.graph.CloneViaSerialization();
                    var report=UnityGraphReader.ReadAndAnalyze(new[]{asset});
                    var rules=report.findings.Select(f=>f.rule).Distinct().OrderBy(x=>x).ToArray();
                    var wanted=expected[i].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
                    // Existing chain fixtures also contain redundant assignments under the new rule.
                    if(i==11)wanted=wanted.Concat(new[]{"SG009","SG010"}).OrderBy(x=>x).ToArray();
                    if(i==8 || i==9 || (i>=20 && i<=23))wanted=wanted.Concat(new[]{"SG009"}).OrderBy(x=>x).ToArray();
                    if(!rules.SequenceEqual(wanted))throw new Exception(asset.name+": expected ["+string.Join(",",wanted)+"], got ["+string.Join(",",rules)+"]");
                    if(i!=16 && !report.complete)throw new Exception(asset.name+": incomplete extraction");
                }
                finally {UnityEngine.Object.DestroyImmediate(asset);}
            }
            Debug.Log("Demo suite: 34 serialized stock-node cases passed. Not experimental thesis evidence.");
        }
    }
}
