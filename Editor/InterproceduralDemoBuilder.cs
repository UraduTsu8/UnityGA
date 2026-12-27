using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;
namespace ThesisAnalyzer
{
    public static class InterproceduralDemoBuilder
    {
        public static readonly string[] Names={"39_ParentZeroIntoChild","40_ParentNonzeroIntoChild","41_ChildZeroIntoParent","42_ChildNonzeroIntoParent","43_FlowWriteThroughCall","44_GraphScopesAreSeparate","45_ChildMaySkipFlowWrite","46_FlowStoreOverwrittenInChild","47_TwoLevelValueForwarding","48_TwoInstancesDifferentInputs"};
        static readonly string[] Present={"SG006","","SG006","","","SG008","SG008","SG009","SG006","SG006"};
        static readonly string[] Absent={"","SG006","","SG006","SG008","","","","",""};
        public static ScriptGraphAsset Build(int kind)
        {
            if(kind<0||kind>=Names.Length)throw new ArgumentOutOfRangeException(nameof(kind));
            var asset=ScriptableObject.CreateInstance<ScriptGraphAsset>();asset.name=Names[kind];asset.graph=new FlowGraph();var root=asset.graph;
            var start=Add(root,new Start(),0,0);var after=Setter(root,"result",VariableKind.Graph,1100,0);
            var child=Body(out var input,out var output);var work=Setter(child,kind>=4&&kind<=7?"health":"result",kind>=4&&kind<=7&&kind!=5?VariableKind.Flow:VariableKind.Graph,350,0);
            C(child,input.controlOutputs["enter"],work.assign);C(child,work.assigned,output.controlInputs["exit"]);
            if(kind<=3 || kind>=8)
            {
                if(kind==2||kind==3)D(child,Add(child,new Literal(typeof(float),kind==2?0f:2f),0,250).output,output.valueInputs["answer"]);
                else
                {
                    var div=Add(child,new ScalarDivide(),0,250);D(child,input.valueOutputs["amount"],div.divisor);D(child,div.quotient,work.input);D(child,div.quotient,output.valueInputs["answer"]);
                }
            }
            else
            {
                if(kind==6)
                {
                    input.controlOutputs["enter"].Disconnect();child.variables.Set("choose",true);
                    var read=Add(child,new GetVariable{kind=VariableKind.Graph},0,450);read.defaultValues[read.name.key]="choose";
                    var branch=Add(child,new If(),0,0);D(child,read.value,branch.condition);C(child,input.controlOutputs["enter"],branch.enter);C(child,branch.ifTrue,work.assign);C(child,branch.ifFalse,output.controlInputs["exit"]);
                }
            }
            if(kind==8)
            {
                var wrapper=Body(out var wi,out var wo);var inside=Sub(wrapper,child,350,0);
                C(wrapper,wi.controlOutputs["enter"],inside.controlInputs["enter"]);C(wrapper,inside.controlOutputs["exit"],wo.controlInputs["exit"]);
                D(wrapper,wi.valueOutputs["amount"],inside.valueInputs["amount"]);D(wrapper,inside.valueOutputs["answer"],wo.valueInputs["answer"]);child=wrapper;
            }
            var sub=Sub(root,child,400,0);C(root,start.trigger,sub.controlInputs["enter"]);C(root,sub.controlOutputs["exit"],after.assign);
            if(kind==0||kind==1||kind>=8)D(root,Add(root,new Literal(typeof(float),kind==1?2f:0f),0,250).output,sub.valueInputs["amount"]);
            if(kind==2||kind==3){var div=Add(root,new ScalarDivide(),750,250);D(root,sub.valueOutputs["answer"],div.divisor);D(root,div.quotient,after.input);}
            if(kind==0||kind==1||kind>=8)D(root,sub.valueOutputs["answer"],after.input);
            if(kind>=4&&kind<=6)
            {var read=Add(root,new GetVariable{kind=kind==5?VariableKind.Graph:VariableKind.Flow},750,250);read.defaultValues[read.name.key]="health";D(root,read.value,after.input);}
            if(kind==7)
            {start.trigger.Disconnect();var first=Setter(root,"health",VariableKind.Flow,150,0);C(root,start.trigger,first.assign);C(root,first.assigned,sub.controlInputs["enter"]);}
            if(kind==9)
            {
                // Shared body; GUIDs match, graph-instance paths must not.
                var other=Sub(root,child,400,600);var otherEvent=Add(root,new Update(),0,600);var otherSink=Setter(root,"other",VariableKind.Graph,1100,600);
                C(root,otherEvent.trigger,other.controlInputs["enter"]);C(root,other.controlOutputs["exit"],otherSink.assign);
                D(root,Add(root,new Literal(typeof(float),2f),0,850).output,other.valueInputs["amount"]);D(root,other.valueOutputs["answer"],otherSink.input);
            }
            return asset;
        }
        static FlowGraph Body(out GraphInput input,out GraphOutput output)
        {
            var g=new FlowGraph();g.controlInputDefinitions.Add(new ControlInputDefinition{key="enter"});g.controlOutputDefinitions.Add(new ControlOutputDefinition{key="exit"});
            g.valueInputDefinitions.Add(new ValueInputDefinition{key="amount",type=typeof(float),hasDefaultValue=true,defaultValue=1f});g.valueOutputDefinitions.Add(new ValueOutputDefinition{key="answer",type=typeof(float)});
            input=Add(g,new GraphInput(),0,0);output=Add(g,new GraphOutput(),750,0);return g;
        }
        static SubgraphUnit Sub(FlowGraph g,FlowGraph child,float x,float y){var sub=new SubgraphUnit();sub.nest.source=GraphSource.Embed;sub.nest.embed=child;return Add(g,sub,x,y);}
        static T Add<T>(FlowGraph g,T n,float x,float y)where T:Unit{n.position=new Vector2(x,y);g.units.Add(n);n.EnsureDefined();return n;}
        static SetVariable Setter(FlowGraph g,string name,VariableKind kind,float x,float y){var n=Add(g,new SetVariable{kind=kind},x,y);n.defaultValues[n.name.key]=name;D(g,Add(g,new Literal(typeof(float),0f),x,y+200).output,n.input);return n;}
        static void C(FlowGraph g,ControlOutput a,ControlInput b){g.controlConnections.Add(new ControlConnection(a,b));}
        static void D(FlowGraph g,ValueOutput a,ValueInput b){var old=b.hasValidConnection?b.connection.source.unit as Literal:null;b.Disconnect();g.valueConnections.Add(new ValueConnection(a,b));if(old!=null&&!old.output.validConnections.Any())g.units.Remove(old);}
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Validate Interprocedural Demo Suite",false,173)]
        public static void Validate()
        {
            for(int i=0;i<Names.Length;i++)
            {
                var asset=Build(i);try
                {
                    asset.graph=asset.graph.CloneViaSerialization();var report=UnityGraphReader.ReadAndAnalyze(new[]{asset});
                    if(!report.complete)throw new Exception(asset.name+": incomplete extraction");
                    foreach(var rule in Present[i].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries))if(!report.findings.Any(f=>f.rule==rule))throw new Exception(asset.name+": missing "+rule);
                    foreach(var rule in Absent[i].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries))if(report.findings.Any(f=>f.rule==rule))throw new Exception(asset.name+": unexpected "+rule);
                    if(i==9&&report.findings.Count(f=>f.rule=="SG006")!=1)throw new Exception(asset.name+": expected exactly one zero-divisor instance");
                }finally{UnityEngine.Object.DestroyImmediate(asset);}
            }
            Debug.Log("Interprocedural demo suite: 10 serialized stock-node cases passed.");
        }
    }
}
