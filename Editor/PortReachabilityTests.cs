using System;
using System.Linq;

namespace ThesisAnalyzer
{
    public static class PortReachabilityTests
    {
        public static int Run()
        {
            int passed=0;
            Action<bool,string> check=(ok,name)=>{if(!ok) throw new Exception("FAILED: "+name); passed++;};
            var g=new GraphModel {hasControlPorts=true};
            var entry=new Node {id="event",entry=true,executable=true}; entry.controlOutputs.Add("trigger");
            var split=new Node {id="routes",executable=true};
            split.controlInputs.AddRange(new[]{"a","b"}); split.controlOutputs.AddRange(new[]{"x","y"});
            split.transitions.Add(new ControlTransition{input="a",output="x"});
            split.transitions.Add(new ControlTransition{input="b",output="y"});
            var target=new Node{id="target",executable=true}; target.controlInputs.Add("in");
            g.nodes.AddRange(new[]{entry,split,target});
            g.edges.Add(new Edge{source="event",sourcePort="trigger",target="routes",targetPort="a"});
            g.edges.Add(new Edge{source="routes",sourcePort="y",target="target",targetPort="in"});
            check(StructuralAnalyzer.Analyze(g).Single().nodeIds.Single()=="target","independent input does not activate unrelated output");
            g.edges[0].targetPort="b";
            check(StructuralAnalyzer.Analyze(g).Count==0,"correct input activates target");
            g.edges[0].targetPort="a";
            var event2=new Node{id="event2",entry=true,executable=true}; event2.controlOutputs.Add("trigger"); g.nodes.Add(event2);
            g.edges.Add(new Edge{source="event2",sourcePort="trigger",target="routes",targetPort="b"});
            check(StructuralAnalyzer.Analyze(g).Count==0,"multiple port-level event roots");
            g.edges.RemoveAt(2); split.transitions.Add(new ControlTransition{input="a",output="y"});
            check(StructuralAnalyzer.Analyze(g).Count==0,"explicit conservative fallback activates all outputs");
            split.transitions.RemoveAt(2);
            g.nodes.Add(new Node{id="value"}); g.edges.Add(new Edge{source="value",target="target",data=true});
            check(StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG002"),"data feeding port-unreachable target is unused");
            g.edges[0].targetPort="missing"; bool rejected=false;
            try {StructuralAnalyzer.Analyze(g);} catch(ArgumentException) {rejected=true;}
            check(rejected,"unknown control port is rejected");
            check(StructuralAnalyzer.Analyze(new GraphModel{hasControlPorts=true}).Count==0,"empty port graph");
            // Iterative traversal on a long chain, including internal transitions.
            var large=new GraphModel{hasControlPorts=true};
            for(int i=0;i<10000;i++)
            {
                var n=new Node{id=i.ToString(),entry=i==0,executable=true};
                n.controlInputs.Add("in"); n.controlOutputs.Add("out");
                n.transitions.Add(new ControlTransition{input="in",output="out"}); large.nodes.Add(n);
                if(i>0) large.edges.Add(new Edge{source=(i-1).ToString(),sourcePort="out",target=i.ToString(),targetPort="in"});
            }
            check(StructuralAnalyzer.Analyze(large).Count==0,"10000 nodes at port level without recursive traversal");
            return passed;
        }
    }
}
