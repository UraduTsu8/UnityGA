using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;

namespace ThesisAnalyzer
{
    public static class DemoBuilder
    {
        [MenuItem("Tools/Graph Analyzer/Developer/Demo Graphs/Create Rule Demo Graphs",false,140)]
        public static void Create()
        {
            // New directory on every invocation: never overwrite user edits.
            var folder=AssetDatabase.GenerateUniqueAssetPath("Assets/ThesisStandardExamples");
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            for(var kind=0;kind<48;kind++)
            {
                var asset=kind<34?Build(kind):kind<38?NestedDemoBuilder.Build(kind-34):InterproceduralDemoBuilder.Build(kind-38);
                AssetDatabase.CreateAsset(asset,folder+"/"+asset.name+".asset");
                EditorUtility.SetDirty(asset);
            }
            AssetDatabase.SaveAssets();
            Selection.activeObject=AssetDatabase.LoadAssetAtPath<ScriptGraphAsset>(folder+"/01_Clean.asset");
            EditorGUIUtility.PingObject(Selection.activeObject);
            EditorUtility.DisplayDialog("Demo graphs created",folder+"\nCreated 48 graphs. Open Tools > Graph Analyzer > Open Analyzer.\nDefective and cyclic examples are for static analysis; do not execute them.","OK");
        }
        public static ScriptGraphAsset Build(int kind)
        {
            if(kind<0 || kind>=34)throw new ArgumentOutOfRangeException(nameof(kind));
                var names=new [] {"01_Clean","02_Unreachable","03_TwoEvents","04_UnusedValues","05_ValueCycle","06_Nested","07_PortIsolation","08_BothPorts","09_ControlCycle","10_ControlCycleFixed","11_UnityMissingCondition","12_ConditionFixed","13_ZeroDivisor","14_DivisionFixed","15_LiteralZeroDivisor","16_UnusedDivision","17_MissingSubgraph","18_NestedClean","19_DisconnectedIsland","20_UsedLiteral","21_Scale50","22_Scale200","23_Scale1000","24_Scale1000Island","25_ReadBeforeWrite","26_WriteBeforeRead","27_BranchSkipsWrite","28_BothBranchesWrite","29_EventReadsBeforeWrite","30_GraphDefault","31_ComputedZeroDivisor","32_ComputedDivisorFixed","33_OverwrittenAssignment","34_ReadBeforeOverwrite"};
                var asset=ScriptableObject.CreateInstance<ScriptGraphAsset>();
                asset.name=names[kind];
                asset.graph=new FlowGraph();
                var graph=asset.graph;
                graph.variables.Set("score",0f);
                var start=Add(graph,new Start(),40,50);
                var step=Add(graph,new SetVariable {kind=VariableKind.Graph},330,50);
                graph.controlConnections.Add(new ControlConnection(start.controlOutputs.First(),step.assign));
                if(kind==1) Add(graph,new SetVariable {kind=VariableKind.Graph},330,320);
                if(kind==2)
                {
                    var update=Add(graph,new Update(),40,320);
                    var second=Add(graph,new SetVariable {kind=VariableKind.Graph},330,320);
                    graph.controlConnections.Add(new ControlConnection(update.controlOutputs.First(),second.assign));
                }
                if(kind==3)
                {
                    var a=Add(graph,new GetVariable {kind=VariableKind.Graph},40,330);
                    var b=Add(graph,new GetVariable {kind=VariableKind.Graph},330,330);
                    ConnectValue(graph,a.value,b.name);
                }
                if(kind==4)
                {
                    var a=Add(graph,new GetVariable {kind=VariableKind.Graph},40,330);
                    var b=Add(graph,new GetVariable {kind=VariableKind.Graph},330,330);
                    ConnectValue(graph,a.value,b.name);
                    ConnectValue(graph,b.value,a.name);
                    ConnectValue(graph,b.value,step.input);
                }
                if(kind==5)
                {
                    var sub=new SubgraphUnit();
                    sub.nest.source=GraphSource.Embed;
                    sub.nest.embed=new FlowGraph();
                    Add(graph,sub,650,50);
                    var inner=sub.nest.graph;
                    var innerStart=Add(inner,new Start(),40,50);
                    var innerStep=Add(inner,new SetVariable {kind=VariableKind.Graph},330,50);
                    inner.controlConnections.Add(new ControlConnection(innerStart.controlOutputs.First(),innerStep.assign));
                    Add(inner,new SetVariable {kind=VariableKind.Graph},330,330);
                }
                if(kind==6 || kind==7)
                {
                    var routes=Add(graph,new ToggleFlow(),650,50);
                    var hidden=Add(graph,new SetVariable {kind=VariableKind.Graph},980,300);
                    graph.controlConnections.Add(new ControlConnection(step.assigned,routes.turnOn));
                    graph.controlConnections.Add(new ControlConnection(routes.turnedOff,hidden.assign));
                    if(kind==7)
                    {
                        var update=Add(graph,new Update(),330,400);
                        graph.controlConnections.Add(new ControlConnection(update.controlOutputs.First(),routes.turnOff));
                    }
                }
                if(kind==8 || kind==9)
                {
                    var next=Add(graph,new SetVariable{kind=VariableKind.Graph},650,50);
                    graph.controlConnections.Add(new ControlConnection(step.assigned,next.assign));
                    if(kind==8)graph.controlConnections.Add(new ControlConnection(next.assigned,step.assign));
                }
                if(kind==10 || kind==11)
                {
                    var branch=Add(graph,new If(),650,50);
                    graph.controlConnections.Add(new ControlConnection(step.assigned,branch.enter));
                    var sink=Add(graph,new SetVariable{kind=VariableKind.Graph},950,50);
                    graph.controlConnections.Add(new ControlConnection(branch.ifTrue,sink.assign));
                    if(kind==11)
                    {
                        var condition=Add(graph,new Literal(typeof(bool),true),350,330);
                        ConnectValue(graph,condition.output,branch.condition);
                    }
                }
                if(kind>=12 && kind<=15)
                {
                    var division=Add(graph,new ScalarDivide(),40,330);
                    division.defaultValues["divisor"]=kind==13?2f:0f;
                    if(kind!=15)ConnectValue(graph,division.quotient,step.input);
                    if(kind==14)
                    {
                        var zero=Add(graph,new Literal(typeof(float),0f),40,590);
                        ConnectValue(graph,zero.output,division.divisor);
                    }
                }
                if(kind==16)
                {
                    var missing=new SubgraphUnit();missing.nest.source=GraphSource.Macro;
                    Add(graph,missing,650,50);
                }
                if(kind==17)
                {
                    var sub=new SubgraphUnit();sub.nest.source=GraphSource.Embed;sub.nest.embed=new FlowGraph();
                    Add(graph,sub,650,50);
                    var innerStart=Add(sub.nest.graph,new Start(),40,50);
                    var innerStep=Add(sub.nest.graph,new SetVariable{kind=VariableKind.Graph},330,50);
                    sub.nest.graph.controlConnections.Add(new ControlConnection(innerStart.controlOutputs.First(),innerStep.assign));
                }
                if(kind==18)
                {
                    SetVariable previous=null;
                    for(int i=0;i<3;i++)
                    {
                        var item=Add(graph,new SetVariable{kind=VariableKind.Graph},330+i*300,350);
                        if(previous!=null)graph.controlConnections.Add(new ControlConnection(previous.assigned,item.assign));
                        previous=item;
                    }
                }
                if(kind==19)
                {
                    var points=Add(graph,new Literal(typeof(float),10f),40,330);
                    ConnectValue(graph,points.output,step.input);
                }
                if(kind>=20 && kind<=23)
                {
                    int total=kind==20?50:kind==21?200:1000;
                    var previous=step;
                    for(int i=3;i<total;i++)
                    {
                        var item=Add(graph,new SetVariable{kind=VariableKind.Graph},40+(i%10)*300,50+(i/10)*260);
                        if(kind!=23 || i!=total-10)graph.controlConnections.Add(new ControlConnection(previous.assigned,item.assign));
                        previous=item;
                    }
                }
                if(kind>=24 && kind<=29)
                {
                    var read=Add(graph,new GetVariable {kind=VariableKind.Graph},40,330);
                    read.defaultValues["name"]="health";
                    ConnectValue(graph,read.value,step.input);
                    var writer=Add(graph,new SetVariable {kind=VariableKind.Graph},650,330);
                    writer.defaultValues["name"]="health";
                    if(kind==24)graph.controlConnections.Add(new ControlConnection(step.assigned,writer.assign));
                    if(kind==25)
                    {
                        start.controlOutputs.First().Disconnect();
                        graph.controlConnections.Add(new ControlConnection(start.controlOutputs.First(),writer.assign));
                        graph.controlConnections.Add(new ControlConnection(writer.assigned,step.assign));
                    }
                    if(kind==26 || kind==27)
                    {
                        start.controlOutputs.First().Disconnect();
                        graph.variables.Set("choose",false);
                        var condition=Add(graph,new GetVariable {kind=VariableKind.Graph},-220,580);
                        condition.defaultValues["name"]="choose";
                        var branch=Add(graph,new If(),40,580);
                        ConnectValue(graph,condition.value,branch.condition);
                        graph.controlConnections.Add(new ControlConnection(start.controlOutputs.First(),branch.enter));
                        graph.controlConnections.Add(new ControlConnection(branch.ifTrue,writer.assign));
                        graph.controlConnections.Add(new ControlConnection(writer.assigned,step.assign));
                        if(kind==26)graph.controlConnections.Add(new ControlConnection(branch.ifFalse,step.assign));
                        else
                        {
                            var other=Add(graph,new SetVariable {kind=VariableKind.Graph},650,580);
                            other.defaultValues["name"]="health";
                            graph.controlConnections.Add(new ControlConnection(branch.ifFalse,other.assign));
                            graph.controlConnections.Add(new ControlConnection(other.assigned,step.assign));
                        }
                    }
                    if(kind==28 || kind==29)
                    {
                        var update=Add(graph,new Update(),330,580);
                        graph.controlConnections.Add(new ControlConnection(update.controlOutputs.First(),writer.assign));
                        if(kind==29)graph.variables.Set("health",100f);
                    }
                }
                if(kind==30 || kind==31)
                {
                    var subtract=Add(graph,new ScalarSubtract(),40,350);
                    subtract.defaultValues["minuend"]=5f;
                    subtract.defaultValues["subtrahend"]=kind==30?5f:2f;
                    var divide=Add(graph,new ScalarDivide(),330,350);
                    ConnectValue(graph,subtract.difference,divide.divisor);
                    ConnectValue(graph,divide.quotient,step.input);
                }
                if(kind==32 || kind==33)
                {
                    var overwrite=Add(graph,new SetVariable{kind=VariableKind.Graph},650,50);
                    graph.controlConnections.Add(new ControlConnection(step.assigned,overwrite.assign));
                    if(kind==33)
                    {
                        var read=Add(graph,new GetVariable{kind=VariableKind.Graph},330,330);
                        ConnectValue(graph,read.value,overwrite.input);
                    }
                }
            return asset;
        }
        static void ConnectValue(FlowGraph graph,ValueOutput source,ValueInput destination)
        {
            destination.Disconnect();
            graph.valueConnections.Add(new ValueConnection(source,destination));
            foreach(var orphan in graph.units.OfType<Literal>().Where(v=>v.position==new Vector2(-220,50)
                && !v.output.validConnections.Any()).ToArray())graph.units.Remove(orphan);
        }
        static T Add<T>(FlowGraph graph,T unit,float x,float y) where T:Unit
        {
            unit.position=new Vector2(x,y);
            graph.units.Add(unit);
            unit.EnsureDefined();
            if(unit is SetVariable)
            {
                unit.defaultValues["name"]="score";
                var value=graph.units.OfType<Literal>().FirstOrDefault(v=>v.position==new Vector2(-220,50));
                if(value==null)value=Add(graph,new Literal(typeof(float),0f),-220,50);
                ConnectValue(graph,value.output,((SetVariable)(Unit)unit).input);
            }
            if(unit is GetVariable) unit.defaultValues["name"]="score";
            if(unit.GetType().Assembly != typeof(FlowGraph).Assembly)
                throw new InvalidOperationException("Demo graph contains a non-standard unit: "+unit.GetType().FullName);
            return unit;
        }
    }
}
