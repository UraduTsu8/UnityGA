using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace ThesisAnalyzer
{
    public static class VariableOrderTests
    {
        static GraphModel Make()
        {
            var g=new GraphModel{path="test",hasControlPorts=true,variableOrderSupported=true};
            var e=new Node{id="event",entry=true,executable=true};e.controlOutputs.Add("trigger");g.nodes.Add(e);
            foreach(var id in new[]{"writer","sink"})
            {
                var n=new Node{id=id,executable=true,writesVariable=id=="writer"?"health":"score"};
                n.controlInputs.Add("assign");n.controlOutputs.Add("assigned");
                n.transitions.Add(new ControlTransition{input="assign",output="assigned"});
                n.valueRequirements.Add(new ValueRequirement{input="input",destination="assign",destinationIsControl=true});g.nodes.Add(n);
            }
            g.nodes.Add(new Node{id="read",readsVariable="health"});
            g.edges.Add(new Edge{source="read",sourcePort="value",target="sink",targetPort="input",data=true});
            return g;
        }
        static void Link(GraphModel g,string from,string to)
        {g.edges.Add(new Edge{source=from,sourcePort=from=="event"?"trigger":"assigned",target=to,targetPort="assign"});}
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Run Variable Order Tests",false,159)]
        public static void Run()
        {
            int passed=0;Action<bool,string> check=(ok,name)=>{if(!ok)throw new Exception(name);passed++;};
            var g=Make();Link(g,"event","sink");Link(g,"sink","writer");
            var f=VariableOrderAnalysis.Analyze(g).Single();
            check(f.nodeIds.SequenceEqual(new[]{"read","sink"}),"affected read and consuming action");
            check(f.evidenceNodeIds.SequenceEqual(new[]{"event","sink"}),"shortest witness avoids later writer");
            check(f.evidencePorts.Count==2,"exact control ports recorded");
            g=Make();Link(g,"event","writer");Link(g,"writer","sink");
            check(VariableOrderAnalysis.Analyze(g).Count==0,"preceding assignment suppresses candidate");
            Link(g,"event","sink");
            check(VariableOrderAnalysis.Analyze(g).Count==1,"bypass path survives merge");
            g.initializedVariables.Add("health");
            check(VariableOrderAnalysis.Analyze(g).Count==0,"graph default initializes variable");
            g.initializedVariables.Clear();g.nodes.Single(n=>n.id=="read").variableFallback=true;
            check(VariableOrderAnalysis.Analyze(g).Count==0,"fallback handles undefined variable");
            g.nodes.Single(n=>n.id=="read").variableFallback=false;g.variableOrderSupported=false;
            check(VariableOrderAnalysis.Analyze(g).Count==0,"unsupported context skipped");
            g=Make();Link(g,"event","writer");
            check(VariableOrderAnalysis.Analyze(g).Count==0,"unreachable consumer excluded");
            g=Make();Link(g,"event","sink");Link(g,"sink","sink");
            check(VariableOrderAnalysis.Analyze(g).Count==1,"cycle terminates");
            g.edges.RemoveAll(e=>e.data);
            check(VariableOrderAnalysis.Analyze(g).Count==0,"unused getter excluded");
            g=Make();Link(g,"event","writer");
            g.edges.Single(e=>e.data).target="writer";
            check(VariableOrderAnalysis.Analyze(g).Count==1,"self-read occurs before assignment");
            g=Make();Link(g,"event","sink");
            var value=new Node{id="expression"};
            value.valueRequirements.Add(new ValueRequirement{input="a",destination="result"});g.nodes.Add(value);
            g.edges.Single(e=>e.data).target="expression";g.edges.Single(e=>e.data).targetPort="a";
            g.edges.Add(new Edge{source="expression",sourcePort="result",target="sink",targetPort="input",data=true});
            check(VariableOrderAnalysis.Analyze(g).Count==1,"transitive lazy value requirement");
            value.valueRequirements[0].destination="other";
            check(VariableOrderAnalysis.Analyze(g).Count==0,"unrelated output is not a dependency");
            g=Make();Link(g,"event","writer");Link(g,"writer","sink");
            var branch=new Node{id="branch",executable=true};branch.controlInputs.Add("enter");
            branch.controlOutputs.AddRange(new[]{"true","false"});
            branch.transitions.Add(new ControlTransition{input="enter",output="true"});
            branch.transitions.Add(new ControlTransition{input="enter",output="false"});g.nodes.Add(branch);
            g.edges.RemoveAll(e=>e.source=="event");
            g.edges.Add(new Edge{source="event",sourcePort="trigger",target="branch",targetPort="enter"});
            g.edges.Add(new Edge{source="branch",sourcePort="true",target="writer",targetPort="assign"});
            g.edges.Add(new Edge{source="branch",sourcePort="false",target="sink",targetPort="assign"});
            check(VariableOrderAnalysis.Analyze(g).Count==1,"unknown condition retains bypass");
            branch.infeasibleControlOutput="false";
            check(VariableOrderAnalysis.Analyze(g).Count==0,"constant true excludes impossible bypass");
            branch.infeasibleControlOutput="true";
            check(VariableOrderAnalysis.Analyze(g).Count==1,"constant false preserves real bypass");
            g=Make();Link(g,"event","sink");
            var sink2=Make().nodes.Single(n=>n.id=="sink");sink2.id="sink2";g.nodes.Add(sink2);Link(g,"sink","sink2");
            g.nodes.Add(new Node{id="read2",readsVariable="health"});
            g.edges.Add(new Edge{source="read2",sourcePort="value",target="sink2",targetPort="input",data=true});
            check(VariableOrderAnalysis.Analyze(g).Count==2,"shared variable preserves distinct getter findings");
            g.nodes.Single(n=>n.id=="read2").readsVariable="mana";
            Link(g,"event","writer");g.edges.RemoveAll(e=>e.source=="event" && e.target=="sink");Link(g,"writer","sink");
            var distinct=VariableOrderAnalysis.Analyze(g);
            check(distinct.Count==1 && distinct[0].nodeIds.Contains("read2"),"different variable uses different assignment barriers");
            Debug.Log("Variable order tests: "+passed+" passed.");
        }
    }
}
