using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace ThesisAnalyzer
{
    public static class SemanticAnalysisTests
    {
        static GraphModel Graph(){var g=new GraphModel{path="semantic-test",assetPath="semantic-test",hasControlPorts=true,variableOrderSupported=true};var root=new Node{id="start",entry=true,executable=true};root.controlOutputs.Add("go");g.nodes.Add(root);return g;}
        static Node Action(GraphModel g,string id){var n=new Node{id=id,executable=true};n.controlInputs.Add("in");n.controlOutputs.Add("out");n.transitions.Add(new ControlTransition{input="in",output="out"});g.nodes.Add(n);return n;}
        static Node Pure(GraphModel g,string id,string op,params ConstantValue[] args){var n=new Node{id=id,valueOperation=op,valueOutput="value"};for(int i=0;i<args.Length;i++){var p="p"+i;n.operationInputs.Add(p);if(args[i]!=null)n.inputValues.Add(new InputValue{port=p,value=args[i]});n.valueRequirements.Add(new ValueRequirement{input=p,destination="value"});}g.nodes.Add(n);return n;}
        static void C(GraphModel g,string s,string sp,string t,string tp="in"){g.edges.Add(new Edge{source=s,sourcePort=sp,target=t,targetPort=tp});}
        static void D(GraphModel g,string s,string sp,string t,string tp){g.edges.Add(new Edge{source=s,sourcePort=sp,target=t,targetPort=tp,data=true});}
        static Node Use(GraphModel g,Node value){var sink=Action(g,"sink");sink.valueRequirements.Add(new ValueRequirement{input="value",destination="in",destinationIsControl=true});C(g,"start","go","sink");D(g,value.id,value.valueOutput,"sink","value");return sink;}
        static Node Branch(GraphModel g){var b=Action(g,"branch");b.controlOutputs.Clear();b.transitions.Clear();b.controlOutputs.AddRange(new[]{"yes","no"});b.transitions.Add(new ControlTransition{input="in",output="yes"});b.transitions.Add(new ControlTransition{input="in",output="no"});b.branchCondition="condition";b.trueOutput="yes";b.falseOutput="no";b.valueRequirements.Add(new ValueRequirement{input="condition",destination="in",destinationIsControl=true});return b;}
        static bool Has(GraphModel g,string rule){return StructuralAnalyzer.Analyze(g).Any(f=>f.rule==rule);}
        static ConstantValue F(float n){return ConstantValue.Number(n);}
        static Node Event(GraphModel g,string id,string role,string name,int count=0,string target="self:test")
        {var n=role=="trigger"?Action(g,id):new Node{id=id,entry=true,executable=true};if(role=="listener"){n.controlOutputs.Add("go");g.nodes.Add(n);}else C(g,"start","go",id);n.eventRole=role;n.eventNamePort="name";n.eventTarget=target;n.eventArgumentCount=count;if(name!=null)n.inputValues.Add(new InputValue{port="name",value=ConstantValue.Text(name)});return n;}
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Run Semantic Analysis Tests",false,158)]
        public static void Run()
        {
            int passed=0;Action<bool,string> check=(ok,label)=>{if(!ok)throw new Exception("Semantic test: "+label);passed++;};
            var g=Graph();var n=Pure(g,"sum","add",F(2),F(3));Use(g,n);
            check(new ValueFlowAnalysis(g).outputs[ValueFlowAnalysis.Key(n.id,"value")].number==5,"float addition");
            n=Pure(g,"compare","greater",null,F(4));D(g,"sum","value","compare","p0");
            var b=Branch(g);g.edges.RemoveAll(e=>!e.data);C(g,"start","go","branch");C(g,"branch","no","sink");D(g,"compare","value","branch","condition");
            check(Has(g,"SG010")&&Has(g,"SG011"),"computed true condition blocks false branch");
            check(!new ControlFlowIndex(g).ReachedNodes().Contains("sink"),"blocked branch removed from effective CFG");
            g.nodes.First(x=>x.id=="sum").inputValues.Clear();
            check(!Has(g,"SG010")&&!Has(g,"SG011")&&b.infeasibleControlOutput==null,"unknown input clears stale branch proof");
            b.inputValues.Add(new InputValue{port="condition",value=ConstantValue.Bool(false)});
            check(!Has(g,"SG010"),"connected unknown overrides default");
            g.edges.RemoveAll(e=>e.target=="branch"&&e.data);
            check(Has(g,"SG010")&&!Has(g,"SG011"),"constant condition without blocked connection");
            g=Graph();n=Pure(g,"divide","divide",null,F(0));Use(g,n);check(Has(g,"SG006"),"unknown numerator with zero divisor");
            n.inputValues[0].value=F(2);check(!Has(g,"SG006"),"nonzero divisor");
            g=Graph();n=Pure(g,"mod","modulo",F(4),F(0));Use(g,n);check(Has(g,"SG012"),"constant modulo zero");
            n.inputValues[1].value=F(3);check(!Has(g,"SG012"),"finite modulo");
            g=Graph();n=Pure(g,"mul","multiply",F(float.MaxValue),F(2));Use(g,n);check(Has(g,"SG012"),"float overflow");
            g.edges.RemoveAll(e=>e.data);check(!Has(g,"SG012"),"unused invalid arithmetic excluded");
            foreach(var op in new[]{"add","subtract","multiply","divide"})
            {g=Graph();n=Pure(g,"identity",op,null,F(op=="add"||op=="subtract"?0:1));Use(g,n);check(Has(g,"SG014"),"identity "+op);n.inputValues[0].value=F(2);check(!Has(g,"SG014"),"nonidentity "+op);}
            g=Graph();n=Pure(g,"not1","not",(ConstantValue)null);var n2=Pure(g,"not2","not",(ConstantValue)null);D(g,"not1","value","not2","p0");Use(g,n2);check(Has(g,"SG014"),"double Boolean negation");
            g=Graph();n=Pure(g,"and","and",ConstantValue.Bool(false),null);check(new ValueFlowAnalysis(g).outputs[ValueFlowAnalysis.Key(n.id,"value")].boolean==false,"left short circuit");
            n.inputValues.Clear();n.inputValues.Add(new InputValue{port="p1",value=ConstantValue.Bool(false)});check(!new ValueFlowAnalysis(g).outputs.ContainsKey(ValueFlowAnalysis.Key(n.id,"value")),"unknown left operand not silently evaluated");
            // A cached Find result is guarded only along the Not Null branch.
            g=Graph();var find=Action(g,"find");find.valueOutput="result";find.nullableOutput="result";find.lazyOutputs.Add("result");
            var access=Action(g,"access");access.dereferenceInput="target";D(g,"find","result","access","target");C(g,"start","go","find");C(g,"find","out","access");
            check(Has(g,"SG013"),"unguarded nullable result");
            b=Branch(g);b.branchCondition=null;b.guardInput="checked";b.guardNotNullOutput="yes";D(g,"find","result","branch","checked");g.edges.RemoveAll(e=>!e.data&&e.source=="find");C(g,"find","out","branch");C(g,"branch","yes","access");
            check(!Has(g,"SG013"),"same cached value guarded");
            C(g,"branch","no","access");check(Has(g,"SG013"),"null-path bypass remains a warning");g.edges.RemoveAll(e=>!e.data&&e.source=="branch"&&e.sourcePort=="no");
            g.edges.RemoveAll(e=>!e.data&&(e.source=="start"||e.source=="find"));C(g,"start","go","branch");check(Has(g,"SG013"),"lazy re-fetch guard does not prove cached identity");
            g=Graph();access=Action(g,"access");access.dereferenceInput="target";access.inputValues.Add(new InputValue{port="target",value=ConstantValue.Null()});C(g,"start","go","access");check(Has(g,"SG013"),"constant null target");access.nullMeansSelf=true;check(!Has(g,"SG013"),"unconnected Unity self default");
            n=Pure(g,"null","literal");n.literalValue=ConstantValue.Null();D(g,"null","value","access","target");check(Has(g,"SG013"),"connected null does not mean self");
            g=Graph();find=Action(g,"find");find.expensiveReason="Find cost candidate.";C(g,"start","go","find");check(!Has(g,"SG015"),"Start lookup not a hot context");g.nodes[0].frameEvent=true;check(Has(g,"SG015"),"Update lookup");
            g.nodes[0].frameEvent=false;var loop=Action(g,"loop");loop.loop=true;loop.loopBody="body";loop.controlOutputs.Add("body");loop.transitions.Add(new ControlTransition{input="in",output="body"});g.edges.RemoveAll(e=>!e.data);C(g,"start","go","loop");C(g,"loop","body","find");check(Has(g,"SG015"),"structured loop body");g.edges.Last().sourcePort="out";check(!Has(g,"SG015"),"after-loop lookup");
            g.edges.RemoveAll(e=>!e.data&&e.source=="start");g.edges.Last().sourcePort="body";check(!Has(g,"SG015"),"unreachable loop ignored");
            g=Graph();Event(g,"trigger","trigger","damage");check(CustomEventAnalysis.Analyze(new[]{g}).Single().severity=="Info","missing listener is scope-limited info");
            var listener=Event(g,"listener","listener"," DAMAGE ");check(CustomEventAnalysis.Analyze(new[]{g}).Count==0,"runtime trim and case matching");listener.eventArgumentCount=1;check(CustomEventAnalysis.Analyze(new[]{g}).Single().severity=="Warning","too few event arguments");g.nodes.First(x=>x.id=="trigger").eventArgumentCount=2;check(CustomEventAnalysis.Analyze(new[]{g}).Single().severity=="Info","extra args are not runtime error");
            listener.inputValues.Clear();check(CustomEventAnalysis.Analyze(new[]{g}).Count==0,"dynamic listener name suppresses absence claim");
            listener.eventTarget=null;check(CustomEventAnalysis.Analyze(new[]{g}).Count==0,"dynamic listener target suppresses absence claim");
            g=Graph();Event(g,"trigger","trigger",null);check(CustomEventAnalysis.Analyze(new[]{g}).Count==0,"dynamic trigger name unknown");
            // Every branch overwrites; changing one exit to an observation invalidates the proof.
            g=Graph();var first=Setter(g,"first");b=Branch(g);var left=Setter(g,"left");var right=Setter(g,"right");C(g,"start","go","first","assign");C(g,"first","assigned","branch");C(g,"branch","yes","left","assign");C(g,"branch","no","right","assign");
            check(Has(g,"SG009"),"all branches overwrite");
            right.writesVariable="other";check(!Has(g,"SG009"),"one branch exits without overwrite");right.writesVariable="score";
            n=new Node{id="read",readsVariable="score"};g.nodes.Add(n);D(g,"read","value","branch","condition");check(!Has(g,"SG009"),"condition observes stored value");
            g.edges.RemoveAll(e=>e.data);g.edges.RemoveAll(e=>e.source=="branch"&&e.sourcePort=="no");C(g,"branch","no","branch");check(!Has(g,"SG009"),"cycle prevents must-overwrite proof");
            g=Graph();find=Action(g,"lazyFind");find.valueOutput="result";find.lazyOutputs.Add("result");find.expensiveReason="Lookup.";var consumer=Action(g,"consumer");consumer.valueRequirements.Add(new ValueRequirement{input="arg",destination="in",destinationIsControl=true});D(g,"lazyFind","result","consumer","arg");C(g,"start","go","consumer");
            check(!StructuralAnalyzer.Analyze(g).Any(f=>f.rule=="SG001"&&f.nodeIds.Contains("lazyFind")),"live lazy Invoke is not an unreachable action");
            g.nodes[0].frameEvent=true;check(Has(g,"SG015"),"lazy Find evaluated by Update consumer");
            g.edges.RemoveAll(e=>e.data);check(!Has(g,"SG015"),"unused lazy Find is not hot");
            check(Has(g,"SG001"),"disconnected executable is still unreachable");
            g=Graph();Event(g,"trigger","trigger","hit",0,"instance:1");Event(g,"listener","listener","hit",1,"instance:2");
            check(CustomEventAnalysis.Analyze(new[]{g}).Single().severity=="Info","arity not compared across distinct targets");
            var other=Graph();Event(other,"remote","listener","hit",1,"instance:1");
            check(CustomEventAnalysis.Analyze(new[]{g,other}).Single().severity=="Warning","explicit target matched across graphs");
            g.edges.Clear();check(CustomEventAnalysis.Analyze(new[]{g,other}).Count==0,"unreachable trigger excluded");
            g=Graph();b=Branch(g);b.inputValues.Add(new InputValue{port="condition",value=ConstantValue.Bool(true)});n=Action(g,"shared");C(g,"start","go","branch");C(g,"branch","yes","shared");C(g,"branch","no","shared");
            var blocked=StructuralAnalyzer.Analyze(g).Single(f=>f.rule=="SG011");check(blocked.nodeIds.SequenceEqual(new[]{"branch"}),"alternative incoming path keeps target reachable");
            g=Graph();find=Action(g,"find");find.nullableOutput="result";b=Branch(g);b.branchCondition=null;b.guardInput="check";b.guardNotNullOutput="yes";var mutation=Action(g,"mutation");mutation.unknownEffects=true;access=Action(g,"access");access.dereferenceInput="target";D(g,"find","result","branch","check");D(g,"find","result","access","target");C(g,"start","go","find");C(g,"find","out","branch");C(g,"branch","yes","mutation");C(g,"mutation","out","access");
            check(Has(g,"SG013"),"unknown side effect invalidates null guard");mutation.unknownEffects=false;check(!Has(g,"SG013"),"known harmless action preserves null guard");
            g=Graph();b=Branch(g);b.inputValues.Add(new InputValue{port="condition",value=ConstantValue.Bool(true)});C(g,"start","go","branch");var dead=Action(g,"dead");C(g,"branch","no","dead");n=Pure(g,"invalid","modulo",F(1),F(0));D(g,"invalid","value","dead","arg");check(!Has(g,"SG012"),"invalid expression only used in impossible branch is inactive");
            Debug.Log("Semantic analysis tests: "+passed+" passed.");
        }
        static Node Setter(GraphModel g,string id){var n=new Node{id=id,executable=true,writesVariable="score"};n.controlInputs.Add("assign");n.controlOutputs.Add("assigned");n.transitions.Add(new ControlTransition{input="assign",output="assigned"});g.nodes.Add(n);return n;}
    }
}
