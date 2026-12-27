using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;
namespace ThesisAnalyzer
{
    public static class NestedDemoBuilder
    {
        public static ScriptGraphAsset Build(int kind)
        {
            if(kind<0||kind>3)throw new ArgumentOutOfRangeException(nameof(kind));
            var asset=ScriptableObject.CreateInstance<ScriptGraphAsset>();asset.name=new[]{"35_NestedCalled","36_NestedUncalled","37_NestedNoReturn","38_NestedIndependentEvent"}[kind];asset.graph=new FlowGraph();
            var outer=asset.graph;var inner=new FlowGraph();inner.controlInputDefinitions.Add(new ControlInputDefinition{key="enter"});inner.controlOutputDefinitions.Add(new ControlOutputDefinition{key="exit"});
            var input=Add(inner,new GraphInput(),0,0);var output=Add(inner,new GraphOutput(),650,0);var work=Setter(inner,300,0);
            inner.controlConnections.Add(new ControlConnection(input.controlOutputs["enter"],work.assign));
            if(kind!=2)inner.controlConnections.Add(new ControlConnection(work.assigned,output.controlInputs["exit"]));
            if(kind==3){var evt=Add(inner,new Start(),0,350);inner.controlConnections.Add(new ControlConnection(evt.trigger,work.assign));}
            var sub=new SubgraphUnit();sub.nest.source=GraphSource.Embed;sub.nest.embed=inner;Add(outer,sub,300,0);
            var start=Add(outer,new Start(),0,0);var after=Setter(outer,650,0);
            if(kind==0||kind==2)outer.controlConnections.Add(new ControlConnection(start.trigger,sub.controlInputs["enter"]));
            outer.controlConnections.Add(new ControlConnection(sub.controlOutputs["exit"],after.assign));return asset;
        }
        static T Add<T>(FlowGraph graph,T node,float x,float y)where T:Unit{node.position=new Vector2(x,y);graph.units.Add(node);node.EnsureDefined();return node;}
        static SetVariable Setter(FlowGraph graph,float x,float y){var set=Add(graph,new SetVariable{kind=VariableKind.Graph},x,y);set.defaultValues[set.name.key]="result";var value=Add(graph,new Literal(typeof(float),1f),x,y+200);graph.valueConnections.Add(new ValueConnection(value.output,set.input));return set;}
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Validate Nested Demo Suite",false,172)]
        public static void Validate()
        {
            int[] expected={0,2,1,0};
            for(int i=0;i<4;i++)
            {
                var asset=Build(i);try
                {
                    asset.graph=asset.graph.CloneViaSerialization();var report=UnityGraphReader.ReadAndAnalyze(new[]{asset});
                    if(!report.complete||report.findings.Count(f=>f.rule=="SG001")!=expected[i])throw new Exception(asset.name+": expected "+expected[i]+" SG001 findings; inspect extraction and nested control links.");
                }finally{UnityEngine.Object.DestroyImmediate(asset);}
            }
            Debug.Log("Nested demo suite: 4 serialized stock-node cases passed.");
        }
    }
}
