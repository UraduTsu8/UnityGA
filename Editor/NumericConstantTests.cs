using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace ThesisAnalyzer
{
    public static class NumericConstantTests
    {
        static Node Binary(string id,string op,float a,float b)
        {
            var n=new Node{id=id,numericOperation=op,numericOutput="out"};
            n.numericInputs.Add(new NumericInput{port="a",hasConstant=true,constant=a});
            n.numericInputs.Add(new NumericInput{port="b",hasConstant=true,constant=b});return n;
        }
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Run Numeric Constant Tests",false,156)]
        public static void Run()
        {
            int count=0;Action<bool,string> check=(ok,name)=>{if(!ok)throw new Exception(name);count++;};
            var g=new GraphModel();var sub=Binary("sub","subtract",5,5);var div=Binary("div","divide",10,2);
            g.nodes.Add(div);g.nodes.Add(sub);g.edges.Add(new Edge{source="sub",sourcePort="out",target="div",targetPort="b",data=true});
            check(NumericConstantAnalysis.ZeroDivisors(g).Contains("div"),"computed zero, reverse node order");
            sub.numericInputs[1].constant=2;
            check(!NumericConstantAnalysis.ZeroDivisors(g).Contains("div"),"nonzero expression");
            sub.numericInputs[0].hasConstant=false;
            check(!NumericConstantAnalysis.ZeroDivisors(g).Contains("div"),"unknown input stays unknown");
            sub.numericInputs[0].hasConstant=true;sub.numericInputs[1].constant=5;
            g.edges[0].sourcePort="unrelated";
            check(!NumericConstantAnalysis.ZeroDivisors(g).Contains("div"),"exact output port required");
            g.edges[0].sourcePort="out";
            g.edges.Add(new Edge{source="sub",sourcePort="out",target="sub",targetPort="a",data=true});
            check(!NumericConstantAnalysis.ZeroDivisors(g).Contains("div"),"cyclic dependency not evaluated");
            g.edges.RemoveAt(1);sub.numericOperation="multiply";sub.numericInputs[0].constant=float.MaxValue;sub.numericInputs[1].constant=2;
            check(!NumericConstantAnalysis.ZeroDivisors(g).Contains("div"),"overflow not propagated as finite constant");
            sub.numericInputs[0].constant=0;sub.numericInputs[1].constant=2;
            check(NumericConstantAnalysis.ZeroDivisors(g).Contains("div"),"multiplication produces zero");
            div.numericInputs[0].hasConstant=false;
            check(NumericConstantAnalysis.ZeroDivisors(g).Contains("div"),"zero divisor known despite unknown numerator");
            var unreachable=new Node{id="unused",numericOperation="divide",numericOutput="out"};
            unreachable.numericInputs.Add(new NumericInput{port="a",hasConstant=true,constant=1});
            unreachable.numericInputs.Add(new NumericInput{port="b",hasConstant=true,constant=0});
            var unused=new GraphModel();unused.nodes.Add(unreachable);
            check(!StructuralAnalyzer.Analyze(unused).Any(f=>f.rule=="SG006"),"unused expression not reported as active divisor");
            var evidenceGraph=new GraphModel();
            var expression=Binary("expression","subtract",7,7);var division=Binary("division","divide",1,3);
            evidenceGraph.nodes.Add(expression);evidenceGraph.nodes.Add(division);
            evidenceGraph.nodes.Add(new Node{id="numerator",numericOperation="literal",numericOutput="out",numericLiteral=10});
            evidenceGraph.edges.Add(new Edge{source="expression",sourcePort="out",target="division",targetPort="b",data=true});
            evidenceGraph.edges.Add(new Edge{source="numerator",sourcePort="out",target="division",targetPort="a",data=true});
            var proof=new Finding();NumericConstantAnalysis.AddEvidence(evidenceGraph,division,proof);
            check(proof.evidenceNodeIds.Count==2 && proof.evidenceNodeIds.Contains("expression") && !proof.evidenceNodeIds.Contains("numerator"),"evidence excludes unrelated numerator");
            check(proof.evidenceEdges.Count==1 && proof.evidenceEdges[0].targetPort=="b" && proof.evidenceKind=="constant-expression","evidence retains exact value connection and kind");
            Debug.Log("Numeric constant tests: "+count+" passed.");
        }
    }
}
