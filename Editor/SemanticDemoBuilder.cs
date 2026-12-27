using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;
namespace ThesisAnalyzer
{
    public static class SemanticDemoBuilder
    {
        public static readonly string[] Names={"01_ConstantCondition","02_DynamicCondition","03_ComputedCondition","04_FloatOverflow","05_FiniteFloat","06_ModuloZero","07_NullMemberTarget","08_LookupWithoutGuard","09_CachedLookupWithGuard","10_AddZero","11_AddNonzero","12_DoubleNot","13_FindInUpdate","14_FindInStart","15_FindInLoop","16_EventMissingListener","17_EventMatched","18_EventArgumentMismatch","19_EventArgumentsMatched","20_BranchDeadStore","21_BranchReadsStoredValue","22_LazyLookupGuard"};
        static readonly string[] Present={"SG010,SG011","","SG010,SG011","SG012","","SG012","SG013","SG013","","SG014","","SG014","SG015","","SG015","SG016","","SG016","","SG009","","SG013"};
        static readonly string[] Absent={"","SG010,SG011","","","SG012","","","","SG013","","SG014","","","SG015","","","SG016","","SG016","","SG009","SG001"};
        [MenuItem("Tools/Graph Analyzer/Developer/Demo Graphs/Create Semantic Demo Graphs",false,141)]
        public static void Create()
        {
            var folder=AssetDatabase.GenerateUniqueAssetPath("Assets/GraphAnalyzerSemanticExamples");AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            for(int i=0;i<Names.Length;i++){var asset=Build(i);AssetDatabase.CreateAsset(asset,folder+"/"+asset.name+".asset");EditorUtility.SetDirty(asset);}AssetDatabase.SaveAssets();
            Selection.activeObject=AssetDatabase.LoadAssetAtPath<ScriptGraphAsset>(folder+"/"+Names[0]+".asset");
            EditorUtility.DisplayDialog("Semantic demos created",Names.Length+" stock-node examples in "+folder+". Analyze them without Play Mode; defective examples must not be executed.","OK");
        }
        public static ScriptGraphAsset Build(int index)
        {
            if(index<0||index>=Names.Length)throw new ArgumentOutOfRangeException(nameof(index));
            var asset=ScriptableObject.CreateInstance<ScriptGraphAsset>();asset.name=Names[index];asset.graph=new FlowGraph();var g=asset.graph;
            var start=Add(g,new Start(),0,0);
            if(index<=2)
            {
                var branch=Add(g,new If(),280,0);C(g,start.trigger,branch.enter);var sink=Sink(g,650,200);C(g,branch.ifFalse,sink.assign);
                if(index==0)D(g,Add(g,new Literal(typeof(bool),true),0,230).output,branch.condition);
                if(index==1){g.variables.Set("choose",true);var read=Add(g,new GetVariable{kind=VariableKind.Graph},0,230);read.defaultValues[read.name.key]="choose";D(g,read.value,branch.condition);}
                if(index==2){var less=Add(g,new Less(),0,230);D(g,Add(g,new Literal(typeof(float),2f),-260,230).output,less.a);less.defaultValues[less.b.key]=3f;D(g,less.comparison,branch.condition);}
            }
            else if(index==3||index==4||index==5||index==9||index==10||index==11)
            {
                var sink=Sink(g,650,0);C(g,start.trigger,sink.assign);
                if(index==3||index==4){var mul=Add(g,new ScalarMultiply(),260,260);D(g,Add(g,new Literal(typeof(float),index==3?float.MaxValue:2f),0,260).output,mul.a);mul.defaultValues[mul.b.key]=3f;D(g,mul.product,sink.input);}
                if(index==5){var mod=Add(g,new ScalarModulo(),260,260);mod.defaultValues[mod.dividend.key]=4f;mod.defaultValues[mod.divisor.key]=0f;D(g,mod.remainder,sink.input);}
                if(index==9||index==10){g.variables.Set("amount",4f);var read=Add(g,new GetVariable{kind=VariableKind.Graph},0,260);read.defaultValues[read.name.key]="amount";var sum=Add(g,new ScalarSum(),280,260);D(g,read.value,sum.multiInputs[0]);sum.defaultValues[sum.multiInputs[1].key]=index==9?0f:2f;D(g,sum.sum,sink.input);}
                if(index==11){var a=Add(g,new Negate(),0,250);D(g,Add(g,new Literal(typeof(bool),true),-260,250).output,a.input);var b=Add(g,new Negate(),300,250);D(g,a.output,b.input);D(g,b.output,sink.input);}
            }
            else if(index>=6&&index<=8 || index==21)
            {
                var member=Add(g,new GetMember(new Member(typeof(GameObject),typeof(GameObject).GetProperty("activeSelf"))),560,260);var sink=Sink(g,880,0);D(g,member.value,sink.input);
                if(index==6){var nil=Add(g,new Null(),260,260);D(g,nil.@null,member.target);C(g,start.trigger,sink.assign);}
                else
                {
                    var find=Find(g,260,0);D(g,find.result,member.target);
                    if(index!=21)C(g,start.trigger,find.enter);
                    if(index==7)C(g,find.exit,sink.assign);
                    else{var check=Add(g,new NullCheck(),560,0);D(g,find.result,check.input);C(g,index==21?start.trigger:find.exit,check.enter);C(g,check.ifNotNull,sink.assign);}
                }
            }
            else if(index>=12&&index<=14)
            {
                var find=Find(g,550,0);
                if(index==12){g.units.Remove(start);var update=Add(g,new Update(),0,0);C(g,update.trigger,find.enter);}
                if(index==13)C(g,start.trigger,find.enter);
                if(index==14){var loop=Add(g,new For(),260,0);C(g,start.trigger,loop.enter);C(g,loop.body,find.enter);}
            }
            else if(index>=15&&index<=18)
            {
                var trigger=Add(g,new TriggerCustomEvent{argumentCount=index==18?1:0},280,0);trigger.defaultValues[trigger.name.key]="damage";C(g,start.trigger,trigger.enter);
                if(index==18)D(g,Add(g,new Literal(typeof(float),10f),0,260).output,trigger.arguments[0]);
                if(index!=15){var listener=Add(g,new CustomEvent{argumentCount=index>=17?1:0},650,0);listener.defaultValues[listener.name.key]=" DAMAGE ";}
            }
            else
            {
                var first=Sink(g,260,0);first.defaultValues[first.name.key]="score";C(g,start.trigger,first.assign);
                var branch=Add(g,new If(),560,0);C(g,first.assigned,branch.enter);g.variables.Set("choose",true);
                var read=Add(g,new GetVariable{kind=VariableKind.Graph},260,260);read.defaultValues[read.name.key]=index==20?"score":"choose";D(g,read.value,branch.condition);
                // A bool value is valid for the condition in the observation-preserving case.
                if(index==20)D(g,Add(g,new Literal(typeof(bool),true),0,400).output,first.input);
                var left=Sink(g,900,0);var right=Sink(g,900,330);left.defaultValues[left.name.key]="score";right.defaultValues[right.name.key]="score";C(g,branch.ifTrue,left.assign);C(g,branch.ifFalse,right.assign);
            }
            return asset;
        }
        static InvokeMember Find(FlowGraph g,float x,float y){var n=Add(g,new InvokeMember(new Member(typeof(GameObject),typeof(GameObject).GetMethod("Find",new[]{typeof(string)}))),x,y);n.defaultValues[n.inputParameters[0].key]="ExampleTarget";return n;}
        static SetVariable Sink(FlowGraph g,float x,float y){var n=Add(g,new SetVariable{kind=VariableKind.Graph},x,y);n.defaultValues[n.name.key]="result";D(g,Add(g,new Literal(typeof(float),0f),x,y+160).output,n.input);return n;}
        static T Add<T>(FlowGraph g,T n,float x,float y) where T:Unit{n.position=new Vector2(x,y);g.units.Add(n);n.EnsureDefined();if(n.failedToDefine)throw new InvalidOperationException(n.GetType().Name+" failed to define");return n;}
        static void C(FlowGraph g,ControlOutput a,ControlInput b){g.controlConnections.Add(new ControlConnection(a,b));}
        static void D(FlowGraph g,ValueOutput a,ValueInput b){var previous=b.hasValidConnection?b.connection.source.unit as Literal:null;b.Disconnect();g.valueConnections.Add(new ValueConnection(a,b));if(previous!=null&&!previous.output.validConnections.Any())g.units.Remove(previous);}
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Validate Semantic Demo Suite",false,174)]
        public static void Validate()
        {
            for(int i=0;i<Names.Length;i++)
            {
                var asset=Build(i);try
                {
                    asset.graph=asset.graph.CloneViaSerialization();var report=UnityGraphReader.ReadAndAnalyze(new[]{asset});
                    if(!report.complete)throw new Exception(asset.name+": extraction incomplete");
                    var rules=report.findings.Select(f=>f.rule).ToArray();
                    foreach(var rule in Present[i].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries))if(!rules.Contains(rule))throw new Exception(asset.name+": missing "+rule);
                    foreach(var rule in Absent[i].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries))if(rules.Contains(rule))throw new Exception(asset.name+": unexpected "+rule);
                }finally{UnityEngine.Object.DestroyImmediate(asset);}
            }
            Debug.Log("Semantic demo suite: "+Names.Length+" serialized stock-node cases passed. This is implementation validation, not experimental accuracy evidence.");
        }
    }
}
