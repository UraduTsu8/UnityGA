using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;

namespace ThesisAnalyzer
{
    // Generates labeled Script Graph Assets of different scale for the experimental comparison
    // "Unity Predictive Debugging" vs "Unity Predictive Debugging + structural analysis".
    // Ground truth is recorded from the generator's own construction, never from diagnostics.
    public static class BenchmarkCorpus
    {
        public const string GeneratorVersion="1.1";
        public static readonly string[] Profiles={"core","api"};

        [Serializable] public sealed class Scale
        {
            public string label;public int multiplicity, targetNodes;
            public Scale(string label,int multiplicity,int targetNodes){this.label=label;this.multiplicity=multiplicity;this.targetNodes=targetNodes;}
        }
        public static List<Scale> DefaultScales()
        {
            return new List<Scale>{new Scale("S",1,150),new Scale("M",2,600),new Scale("L",4,2000),new Scale("XL",8,6000)};
        }
        public static List<Scale> ParseScales(string text)
        {
            // Format: label:multiplicity:targetNodes, separated by commas.
            var result=new List<Scale>();
            foreach(var part in (text??"").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries))
            {
                var p=part.Trim().Split(':');
                if(p.Length!=3 || p[0].Trim().Length==0 || !int.TryParse(p[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out var m)
                    || !int.TryParse(p[2],NumberStyles.Integer,CultureInfo.InvariantCulture,out var t) || m<1 || m>64 || t<1 || t>50000)
                    throw new FormatException("Scale '"+part.Trim()+"' must be label:multiplicity:targetNodes (multiplicity 1..64, nodes 1..50000).");
                if(result.Any(s=>s.label==p[0].Trim()))throw new FormatException("Duplicate scale label "+p[0].Trim());
                result.Add(new Scale(p[0].Trim(),m,t));
            }
            if(result.Count==0)throw new FormatException("At least one scale is required.");
            return result;
        }

        sealed class PendingLabel
        {
            public bool defect;public string kind,description;public string[] rules;public Unit[] units;
        }

        sealed class Builder
        {
            public readonly ScriptGraphAsset asset;public readonly FlowGraph g;
            public readonly List<PendingLabel> labels=new List<PendingLabel>();
            int variable, cell;float ox, oy;
            public int fillerUnits;
            public Builder(string name)
            {
                asset=ScriptableObject.CreateInstance<ScriptGraphAsset>();asset.name=name;asset.graph=new FlowGraph();g=asset.graph;
            }
            public void NextCell(){ox=(cell%8)*1500f;oy=(cell/8)*720f;cell++;}
            public string Fresh(string prefix){return prefix+"_"+(++variable).ToString("D4",CultureInfo.InvariantCulture);}
            public string Declare(string prefix,object value){var name=Fresh(prefix);g.variables.Set(name,value);return name;}
            public T Add<T>(T unit,float dx,float dy) where T:Unit
            {
                unit.position=new Vector2(ox+dx,oy+dy);g.units.Add(unit);unit.EnsureDefined();
                if(unit.failedToDefine)throw new InvalidOperationException(unit.GetType().Name+" failed to define.");
                return unit;
            }
            public void C(ControlOutput a,ControlInput b){g.controlConnections.Add(new ControlConnection(a,b));}
            public void D(ValueOutput a,ValueInput b)
            {
                var previous=b.hasValidConnection?b.connection.source.unit as Literal:null;b.Disconnect();
                g.valueConnections.Add(new ValueConnection(a,b));
                if(previous!=null && !previous.output.validConnections.Any())g.units.Remove(previous);
            }
            public Literal Lit(float value,float dx,float dy){return Add(new Literal(typeof(float),value),dx,dy);}
            public Literal LitB(bool value,float dx,float dy){return Add(new Literal(typeof(bool),value),dx,dy);}
            public Literal LitI(int value,float dx,float dy){return Add(new Literal(typeof(int),value),dx,dy);}
            public Start Begin(float dx=0,float dy=0){return Add(new Start(),dx,dy);}
            public GetVariable Get(string name,float dx,float dy){var n=Add(new GetVariable{kind=VariableKind.Graph},dx,dy);n.defaultValues[n.name.key]=name;return n;}
            public SetVariable Set(string name,ValueOutput value,float dx,float dy)
            {
                var n=Add(new SetVariable{kind=VariableKind.Graph},dx,dy);n.defaultValues[n.name.key]=name;
                D(value??Lit(0f,dx,dy+170).output,n.input);return n;
            }
            public InvokeMember Find(float dx,float dy)
            {
                var n=Add(new InvokeMember(new Member(typeof(GameObject),typeof(GameObject).GetMethod("Find",new[]{typeof(string)}))),dx,dy);
                n.defaultValues[n.inputParameters[0].key]=Fresh("Target");return n;
            }
            public SetVariable SetObject(string name,ValueOutput value,float dx,float dy)
            {
                // Object variable of the graph's own GameObject (object input left at its null default = self).
                var n=Add(new SetVariable{kind=VariableKind.Object},dx,dy);n.defaultValues[n.name.key]=name;
                D(value??Lit(0f,dx,dy+170).output,n.input);return n;
            }
            public InvokeMember Log(float dx,float dy)
            {
                var n=Add(new InvokeMember(new Member(typeof(Debug),typeof(Debug).GetMethod("Log",new[]{typeof(object)}))),dx,dy);
                D(Add(new Literal(typeof(string),Fresh("msg")),dx,dy+170).output,n.inputParameters[0]);return n;
            }
            public InvokeMember SetActive(float dx,float dy)
            {return Add(new InvokeMember(new Member(typeof(GameObject),typeof(GameObject).GetMethod("SetActive",new[]{typeof(bool)}))),dx,dy);}
            public GetMember ActiveSelf(float dx,float dy)
            {return Add(new GetMember(new Member(typeof(GameObject),typeof(GameObject).GetProperty("activeSelf"))),dx,dy);}
            public void Label(bool defect,string kind,string description,string[] rules,params Unit[] units)
            {labels.Add(new PendingLabel{defect=defect,kind=kind,description=description,rules=rules??new string[0],units=units});}
        }

        delegate void Fragment(Builder b);
        sealed class Kind
        {
            public string name;public bool defect;public string[] profiles;public Fragment build;
            public Kind(string name,bool defect,string[] profiles,Fragment build){this.name=name;this.defect=defect;this.profiles=profiles;this.build=build;}
        }
        static readonly string[] Both={"core","api"}, Core={"core"}, Api={"api"};

        // Defect and negative-control catalogue. Every fragment uses fresh variable and event names,
        // so fragments do not interact. Core uses only units whose variable effects are modeled;
        // API adds member calls, Custom Events, Object variables and Subgraphs. Generator 1.1 (analyzer 0.17):
        // variable-order kinds also run in API graphs, where unmodeled units are local barriers.
        static readonly Kind[] Catalogue=
        {
            new Kind("UnreachableAction",true,Both,b=>{
                var lit=b.Lit(1f,300,170);var set=b.Set(b.Declare("v",0f),lit.output,300,0);
                b.Label(true,"UnreachableAction","Assignment node has no incoming control connection",new[]{"SG001","SG002"},set,lit);}),
            new Kind("UnusedValue",true,Core,b=>{
                var get=b.Get(b.Declare("v",1f),0,0);var mul=b.Add(new ScalarMultiply(),300,0);b.D(get.value,mul.a);mul.defaultValues[mul.b.key]=2f;
                b.Label(true,"UnusedValue","Computed value is never consumed",new[]{"SG002"},get,mul);}),
            new Kind("ValueCycle",true,Core,b=>{
                var start=b.Begin();var m1=b.Add(new ScalarMultiply(),300,250);var m2=b.Add(new ScalarMultiply(),600,250);
                m1.defaultValues[m1.b.key]=2f;m2.defaultValues[m2.b.key]=2f;b.D(m1.product,m2.a);b.D(m2.product,m1.a);
                var set=b.Set(b.Declare("v",0f),m2.product,900,0);b.C(start.trigger,set.assign);
                b.Label(true,"ValueCycle","Two arithmetic nodes depend on each other's output",new[]{"SG003"},m1,m2);}),
            new Kind("ControlCycle",true,Core,b=>{
                var start=b.Begin();var a=b.Set(b.Declare("v",0f),null,300,0);var c=b.Set(b.Declare("v",0f),null,650,0);
                b.C(start.trigger,a.assign);b.C(a.assigned,c.assign);b.C(c.assigned,a.assign);
                b.Label(true,"ControlCycle","Control flow returns to an earlier node without an exit",new[]{"SG004"},a,c);}),
            new Kind("MissingCondition",true,Both,b=>{
                var start=b.Begin();var branch=b.Add(new If(),300,0);b.C(start.trigger,branch.enter);
                var set=b.Set(b.Declare("v",0f),null,650,0);b.C(branch.ifTrue,set.assign);
                b.Label(true,"MissingCondition","If node has no condition value",new[]{"SG005"},branch);}),
            new Kind("ZeroDivisor",true,Both,b=>{
                var start=b.Begin();var div=b.Add(new ScalarDivide(),300,250);div.defaultValues[div.dividend.key]=1f;div.defaultValues[div.divisor.key]=0f;
                var set=b.Set(b.Declare("v",0f),div.quotient,650,0);b.C(start.trigger,set.assign);
                b.Label(true,"ZeroDivisor","Division by a literal zero divisor",new[]{"SG006"},div);}),
            new Kind("ComputedZeroDivisor",true,Core,b=>{
                var start=b.Begin();var sub=b.Add(new ScalarSubtract(),0,250);sub.defaultValues[sub.minuend.key]=5f;sub.defaultValues[sub.subtrahend.key]=5f;
                var div=b.Add(new ScalarDivide(),300,250);div.defaultValues[div.dividend.key]=1f;b.D(sub.difference,div.divisor);
                var set=b.Set(b.Declare("v",0f),div.quotient,650,0);b.C(start.trigger,set.assign);
                b.Label(true,"ComputedZeroDivisor","Divisor is a constant expression equal to zero",new[]{"SG006"},sub,div);}),
            new Kind("ReadBeforeWrite",true,Both,b=>{
                var name=b.Fresh("u");var start=b.Begin();var get=b.Get(name,0,250);var use=b.Set(b.Declare("v",0f),get.value,300,0);
                var write=b.Set(name,null,650,0);b.C(start.trigger,use.assign);b.C(use.assigned,write.assign);
                b.Label(true,"ReadBeforeWrite","Undeclared variable is read before its only assignment",new[]{"SG008"},get,use);}),
            new Kind("OverwrittenAssignment",true,Both,b=>{
                var name=b.Declare("v",0f);var start=b.Begin();var first=b.Set(name,b.Lit(1f,300,170).output,300,0);var second=b.Set(name,b.Lit(2f,650,170).output,650,0);
                b.C(start.trigger,first.assign);b.C(first.assigned,second.assign);
                b.Label(true,"OverwrittenAssignment","Assigned value is overwritten before any read",new[]{"SG009"},first,second);}),
            new Kind("ConstantCondition",true,Both,b=>{
                var start=b.Begin();var branch=b.Add(new If(),300,0);b.C(start.trigger,branch.enter);b.D(b.LitB(true,0,250).output,branch.condition);
                var yes=b.Set(b.Declare("v",0f),null,650,0);var no=b.Set(b.Declare("v",0f),null,650,350);b.C(branch.ifTrue,yes.assign);b.C(branch.ifFalse,no.assign);
                b.Label(true,"ConstantCondition","Branch condition is a constant, one branch can never run",new[]{"SG010","SG011"},branch,no);}),
            new Kind("FloatOverflow",true,Core,b=>{
                var start=b.Begin();var lit=b.Lit(float.MaxValue,0,250);var mul=b.Add(new ScalarMultiply(),300,250);b.D(lit.output,mul.a);mul.defaultValues[mul.b.key]=3f;
                var set=b.Set(b.Declare("v",0f),mul.product,650,0);b.C(start.trigger,set.assign);
                b.Label(true,"FloatOverflow","Constant arithmetic overflows to Infinity",new[]{"SG012"},mul,lit);}),
            new Kind("RedundantOperation",true,Core,b=>{
                var start=b.Begin();var get=b.Get(b.Declare("v",4f),0,250);var sum=b.Add(new ScalarSum(),300,250);b.D(get.value,sum.multiInputs[0]);sum.defaultValues[sum.multiInputs[1].key]=0f;
                var set=b.Set(b.Declare("v",0f),sum.sum,650,0);b.C(start.trigger,set.assign);
                b.Label(true,"RedundantOperation","Adding zero is an identity operation",new[]{"SG014"},sum);}),
            new Kind("NullMemberTarget",true,Api,b=>{
                var start=b.Begin();var nil=b.Add(new Null(),0,250);var member=b.ActiveSelf(300,250);b.D(nil.@null,member.target);
                var set=b.Set(b.Declare("v",false),member.value,650,0);b.C(start.trigger,set.assign);
                b.Label(true,"NullMemberTarget","Member is read from a constant null target",new[]{"SG013"},member,nil);}),
            new Kind("UnguardedLookup",true,Api,b=>{
                var start=b.Begin();var find=b.Find(300,0);var member=b.ActiveSelf(650,250);b.D(find.result,member.target);
                var set=b.Set(b.Declare("v",false),member.value,950,0);b.C(start.trigger,find.enter);b.C(find.exit,set.assign);
                b.Label(true,"UnguardedLookup","GameObject.Find result is dereferenced without a null check",new[]{"SG013"},find,member);}),
            new Kind("LookupInUpdate",true,Api,b=>{
                var update=b.Add(new Update(),0,0);var find=b.Find(300,0);b.C(update.trigger,find.enter);
                b.Label(true,"LookupInUpdate","GameObject.Find is called every frame",new[]{"SG015"},find,update);}),
            new Kind("EventWithoutListener",true,Api,b=>{
                var start=b.Begin();var trigger=b.Add(new TriggerCustomEvent{argumentCount=0},300,0);trigger.defaultValues[trigger.name.key]=b.Fresh("evt");b.C(start.trigger,trigger.enter);
                b.Label(true,"EventWithoutListener","Custom Event is triggered but no listener with this name exists",new[]{"SG016"},trigger);}),
            new Kind("EventArityMismatch",true,Api,b=>{
                var name=b.Fresh("evt");var start=b.Begin();var trigger=b.Add(new TriggerCustomEvent{argumentCount=0},300,0);trigger.defaultValues[trigger.name.key]=name;b.C(start.trigger,trigger.enter);
                var listener=b.Add(new CustomEvent{argumentCount=1},650,0);listener.defaultValues[listener.name.key]=name;
                b.Label(true,"EventArityMismatch","Trigger sends fewer arguments than the listener declares",new[]{"SG016"},trigger,listener);}),
            new Kind("IntegerZeroDivisor",true,Both,b=>{
                var start=b.Begin();var div=b.Add(new GenericDivide(),300,250);var zero=b.LitI(0,0,400);b.D(b.LitI(10,0,250).output,div.dividend);b.D(zero.output,div.divisor);
                var set=b.Set(b.Declare("v",0),div.quotient,650,0);b.C(start.trigger,set.assign);
                b.Label(true,"IntegerZeroDivisor","Generic division of integers by a literal zero (throws at runtime)",new[]{"SG006"},div,zero);}),
            new Kind("ReadBeforeWriteAcrossCall",true,Api,b=>{
                var name=b.Fresh("u");var start=b.Begin();var log=b.Log(300,0);var get=b.Get(name,300,450);var use=b.Set(b.Declare("v",0f),get.value,650,0);
                var write=b.Set(name,null,1000,0);b.C(start.trigger,log.enter);b.C(log.exit,use.assign);b.C(use.assigned,write.assign);
                b.Label(true,"ReadBeforeWriteAcrossCall","Undeclared variable is read before its assignment; a Debug.Log call precedes the read",new[]{"SG008"},get,use);}),
            new Kind("ObjectVariableOverwrite",true,Api,b=>{
                var name=b.Fresh("obj");var start=b.Begin();var first=b.SetObject(name,b.Lit(1f,300,170).output,300,0);var second=b.SetObject(name,b.Lit(2f,650,170).output,650,0);
                b.C(start.trigger,first.assign);b.C(first.assigned,second.assign);
                b.Label(true,"ObjectVariableOverwrite","Object variable of the own GameObject is overwritten before any read",new[]{"SG009"},first,second);}),
            new Kind("MissingSubgraph",true,Api,b=>{
                var sub=new SubgraphUnit();sub.nest.source=GraphSource.Macro;b.Add(sub,300,0);
                b.Label(true,"MissingSubgraph","Subgraph node references no graph",new[]{"SG007"},sub);}),

            // Negative controls: same surface shape, correct by construction.
            new Kind("UsedValue",false,Core,b=>{
                var start=b.Begin();var get=b.Get(b.Declare("v",1f),0,250);var mul=b.Add(new ScalarMultiply(),300,250);b.D(get.value,mul.a);mul.defaultValues[mul.b.key]=2f;
                var set=b.Set(b.Declare("v",0f),mul.product,650,0);b.C(start.trigger,set.assign);
                b.Label(false,"UsedValue","Computed value is consumed",null,get,mul,set);}),
            new Kind("AcyclicChain",false,Core,b=>{
                var start=b.Begin();var a=b.Set(b.Declare("v",0f),null,300,0);var c=b.Set(b.Declare("v",0f),null,650,0);b.C(start.trigger,a.assign);b.C(a.assigned,c.assign);
                b.Label(false,"AcyclicChain","Linear control chain",null,a,c);}),
            new Kind("ConnectedCondition",false,Both,b=>{
                var start=b.Begin();var flag=b.Get(b.Declare("flag",true),0,250);var branch=b.Add(new If(),300,0);b.D(flag.value,branch.condition);b.C(start.trigger,branch.enter);
                var set=b.Set(b.Declare("v",0f),null,650,0);b.C(branch.ifTrue,set.assign);
                b.Label(false,"ConnectedCondition","If node with a variable condition",null,branch,flag);}),
            new Kind("NonzeroDivisor",false,Both,b=>{
                var start=b.Begin();var div=b.Add(new ScalarDivide(),300,250);div.defaultValues[div.dividend.key]=1f;div.defaultValues[div.divisor.key]=2f;
                var set=b.Set(b.Declare("v",0f),div.quotient,650,0);b.C(start.trigger,set.assign);
                b.Label(false,"NonzeroDivisor","Division by a nonzero literal",null,div);}),
            new Kind("ComputedNonzeroDivisor",false,Core,b=>{
                var start=b.Begin();var sub=b.Add(new ScalarSubtract(),0,250);sub.defaultValues[sub.minuend.key]=5f;sub.defaultValues[sub.subtrahend.key]=2f;
                var div=b.Add(new ScalarDivide(),300,250);div.defaultValues[div.dividend.key]=1f;b.D(sub.difference,div.divisor);
                var set=b.Set(b.Declare("v",0f),div.quotient,650,0);b.C(start.trigger,set.assign);
                b.Label(false,"ComputedNonzeroDivisor","Constant divisor expression is nonzero",null,sub,div);}),
            new Kind("WriteBeforeRead",false,Both,b=>{
                var name=b.Fresh("u");var start=b.Begin();var write=b.Set(name,null,300,0);var get=b.Get(name,350,250);var use=b.Set(b.Declare("v",0f),get.value,650,0);
                b.C(start.trigger,write.assign);b.C(write.assigned,use.assign);
                b.Label(false,"WriteBeforeRead","Undeclared variable is assigned before it is read",null,get,use,write);}),
            new Kind("ReadBetweenWrites",false,Both,b=>{
                var name=b.Declare("v",0f);var start=b.Begin();var first=b.Set(name,b.Lit(1f,300,170).output,300,0);
                var mid=b.Set(b.Declare("v",0f),b.Get(name,650,250).value,650,0);var second=b.Set(name,b.Lit(2f,1000,170).output,1000,0);
                b.C(start.trigger,first.assign);b.C(first.assigned,mid.assign);b.C(mid.assigned,second.assign);
                b.Label(false,"ReadBetweenWrites","Assigned value is read before it is overwritten",null,first,second);}),
            new Kind("FiniteArithmetic",false,Core,b=>{
                var start=b.Begin();var lit=b.Lit(2f,0,250);var mul=b.Add(new ScalarMultiply(),300,250);b.D(lit.output,mul.a);mul.defaultValues[mul.b.key]=3f;
                var set=b.Set(b.Declare("v",0f),mul.product,650,0);b.C(start.trigger,set.assign);
                b.Label(false,"FiniteArithmetic","Constant arithmetic with a finite result",null,mul,lit);}),
            new Kind("NonIdentityOperation",false,Core,b=>{
                var start=b.Begin();var get=b.Get(b.Declare("v",4f),0,250);var sum=b.Add(new ScalarSum(),300,250);b.D(get.value,sum.multiInputs[0]);sum.defaultValues[sum.multiInputs[1].key]=2f;
                var set=b.Set(b.Declare("v",0f),sum.sum,650,0);b.C(start.trigger,set.assign);
                b.Label(false,"NonIdentityOperation","Addition with a nonzero operand",null,sum);}),
            new Kind("IntegerNonzeroDivisor",false,Both,b=>{
                var start=b.Begin();var div=b.Add(new GenericDivide(),300,250);var two=b.LitI(2,0,400);b.D(b.LitI(10,0,250).output,div.dividend);b.D(two.output,div.divisor);
                var set=b.Set(b.Declare("v",0),div.quotient,650,0);b.C(start.trigger,set.assign);
                b.Label(false,"IntegerNonzeroDivisor","Generic division of integers by a nonzero literal",null,div,two);}),
            new Kind("CallBetweenWrites",false,Api,b=>{
                var name=b.Declare("v",0f);var start=b.Begin();var first=b.Set(name,b.Lit(1f,300,170).output,300,0);
                var branch=b.Add(new If(),650,0);b.D(b.Get(b.Declare("flag",true),400,450).value,branch.condition);
                var call=b.SetActive(1000,0);var second=b.Set(name,b.Lit(2f,1350,170).output,1350,0);var third=b.Set(name,b.Lit(3f,1000,520).output,1000,350);
                b.C(start.trigger,first.assign);b.C(first.assigned,branch.enter);b.C(branch.ifTrue,call.enter);b.C(call.exit,second.assign);b.C(branch.ifFalse,third.assign);
                b.Label(false,"CallBetweenWrites","Branches overwrite the value, but SetActive (may run OnEnable) can read it first",null,first,call,second,third);}),
            new Kind("GuardedLookup",false,Api,b=>{
                var start=b.Begin();var find=b.Find(300,0);var check=b.Add(new NullCheck(),650,0);var member=b.ActiveSelf(950,250);
                b.C(start.trigger,find.enter);b.D(find.result,check.input);b.C(find.exit,check.enter);b.D(find.result,member.target);
                var set=b.Set(b.Declare("v",false),member.value,1250,0);b.C(check.ifNotNull,set.assign);
                b.Label(false,"GuardedLookup","Lookup in Start, result checked before dereference",null,find,member);}),
            new Kind("MatchedEvent",false,Api,b=>{
                var name=b.Fresh("evt");var start=b.Begin();var trigger=b.Add(new TriggerCustomEvent{argumentCount=0},300,0);trigger.defaultValues[trigger.name.key]=name;b.C(start.trigger,trigger.enter);
                var listener=b.Add(new CustomEvent{argumentCount=0},650,0);listener.defaultValues[listener.name.key]=name;
                b.Label(false,"MatchedEvent","Custom Event trigger with a matching listener",null,trigger,listener);}),
            new Kind("AssignedSubgraph",false,Api,b=>{
                var sub=new SubgraphUnit();sub.nest.source=GraphSource.Embed;sub.nest.embed=new FlowGraph();b.Add(sub,300,0);
                var inner=sub.nest.graph;var innerStart=new Start{position=new Vector2(40,50)};inner.units.Add(innerStart);innerStart.EnsureDefined();
                var innerName=b.Fresh("inner");inner.variables.Set(innerName,0f);
                var innerSet=new SetVariable{kind=VariableKind.Graph,position=new Vector2(330,50)};inner.units.Add(innerSet);innerSet.EnsureDefined();innerSet.defaultValues[innerSet.name.key]=innerName;
                var innerLit=new Literal(typeof(float),1f){position=new Vector2(330,250)};inner.units.Add(innerLit);innerLit.EnsureDefined();
                inner.valueConnections.Add(new ValueConnection(innerLit.output,innerSet.input));inner.controlConnections.Add(new ControlConnection(innerStart.trigger,innerSet.assign));
                b.Label(false,"AssignedSubgraph","Subgraph node with an assigned embedded graph",null,sub);}),
        };

        // Clean filler unit: Start -> x := 1 -> If (x < 5) -> y := x * 2 | y := 0. 11 nodes, no findings expected.
        static void Filler(Builder b)
        {
            var x=b.Declare("x",0f);var y=b.Declare("y",0f);
            var start=b.Begin();var setX=b.Set(x,b.Lit(1f,300,170).output,300,0);
            var less=b.Add(new Less(),300,450);b.D(b.Get(x,0,450).value,less.a);less.defaultValues[less.b.key]=5f;
            var branch=b.Add(new If(),650,0);b.D(less.comparison,branch.condition);
            var mul=b.Add(new ScalarMultiply(),650,450);b.D(b.Get(x,350,620).value,mul.a);mul.defaultValues[mul.b.key]=2f;
            var yes=b.Set(y,mul.product,1000,0);var no=b.Set(y,b.Lit(0f,1000,520).output,1000,350);
            b.C(start.trigger,setX.assign);b.C(setX.assigned,branch.enter);b.C(branch.ifTrue,yes.assign);b.C(branch.ifFalse,no.assign);
            b.fillerUnits++;
        }

        static int TotalUnits(FlowGraph graph,HashSet<FlowGraph> seen=null)
        {
            seen=seen??new HashSet<FlowGraph>();if(graph==null || !seen.Add(graph))return 0;
            return graph.units.Count+graph.units.OfType<SubgraphUnit>().Sum(s=>TotalUnits(s.nest.graph,seen));
        }

        static int Stable(string text){unchecked{int h=17;foreach(var c in text)h=h*31+c;return h;}}

        public static IEnumerable<string> KindNames(string profile,bool defects)
        {return Catalogue.Where(k=>k.defect==defects && k.profiles.Contains(profile)).Select(k=>k.name);}

        // Builds one graph in memory. Units are kept for later GUID resolution.
        static Builder Build(string name,string profile,Scale scale,int seed)
        {
            if(!Profiles.Contains(profile))throw new ArgumentException("Unknown profile "+profile);
            var b=new Builder(name);
            var plan=new List<Kind>();
            foreach(var kind in Catalogue.Where(k=>k.profiles.Contains(profile)))
                for(int i=0;i<scale.multiplicity;i++)plan.Add(kind);
            var random=new System.Random(seed^Stable(profile+"|"+scale.label));
            for(int i=plan.Count-1;i>0;i--){int j=random.Next(i+1);var t=plan[i];plan[i]=plan[j];plan[j]=t;}
            foreach(var kind in plan){b.NextCell();kind.build(b);}
            while(b.g.units.Count<scale.targetNodes){b.NextCell();Filler(b);}
            foreach(var unit in b.g.units)
                if(unit.GetType().Assembly!=typeof(FlowGraph).Assembly)throw new InvalidOperationException("Benchmark graph contains a non-standard unit: "+unit.GetType().FullName);
            return b;
        }

        static BenchmarkTruth Truth(Builder b,string assetPath,string profile,Scale scale,int seed)
        {
            var truth=new BenchmarkTruth{generatorVersion=GeneratorVersion,assetPath=assetPath,profile=profile,scaleLabel=scale.label,multiplicity=scale.multiplicity,seed=seed,
                rootNodeCount=b.g.units.Count,totalNodeCount=TotalUnits(b.g),fillerUnits=b.fillerUnits};
            int d=0,c=0;
            foreach(var label in b.labels)
            {
                var ids=label.units.Select(u=>u.guid.ToString()).Distinct().ToList();
                if(label.defect)truth.defects.Add(new BenchmarkDefect{id="D"+(++d).ToString("D3",CultureInfo.InvariantCulture),kind=label.kind,description=label.description,graphPath=assetPath,nodeIds=ids,acceptedRules=label.rules.ToList()});
                else truth.controls.Add(new BenchmarkControl{id="C"+(++c).ToString("D3",CultureInfo.InvariantCulture),kind=label.kind,description=label.description,graphPath=assetPath,nodeIds=ids});
            }
            return truth;
        }

        public static string Signature(ScriptGraphAsset asset)
        {
            var g=asset.graph;
            return string.Join(";",g.units.Select(u=>u.GetType().Name))+"|c"+g.controlConnections.Count+"|v"+g.valueConnections.Count+"|vars"+g.variables.Count();
        }

        public static string Generate(int seed,List<Scale> scales,IEnumerable<string> profiles)
        {
            var folder=AssetDatabase.GenerateUniqueAssetPath("Assets/GraphAnalyzerBenchmark");
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            var manifest=new BenchmarkManifest{createdUtc=DateTime.UtcNow.ToString("O"),generatorVersion=GeneratorVersion,seed=seed,folder=folder};
            var created=new List<KeyValuePair<Builder,BenchmarkTruth>>();
            try
            {
                foreach(var scale in scales)
                    foreach(var profile in profiles)
                    {
                        var name=scale.label+"_"+profile;
                        EditorUtility.DisplayProgressBar("Benchmark corpus","Building "+name,(float)created.Count/Math.Max(1,scales.Count*Profiles.Length));
                        var b=Build(name,profile,scale,seed);var path=folder+"/"+name+".asset";
                        AssetDatabase.CreateAsset(b.asset,path);EditorUtility.SetDirty(b.asset);
                        created.Add(new KeyValuePair<Builder,BenchmarkTruth>(b,Truth(b,path,profile,scale,seed)));
                    }
                AssetDatabase.SaveAssets();
                foreach(var pair in created)
                {
                    var truth=pair.Value;
                    // Labels must resolve in a fresh extraction of the saved asset.
                    var asset=AssetDatabase.LoadAssetAtPath<ScriptGraphAsset>(truth.assetPath);
                    var error=BenchmarkEvaluation.ValidateTruth(truth,UnityGraphReader.ReadAndAnalyze(new[]{asset}));
                    if(error!=null)throw new InvalidOperationException("Generated labels do not resolve: "+error);
                    var truthFile=truth.assetPath.Substring(0,truth.assetPath.Length-".asset".Length)+".truth.json";
                    File.WriteAllText(truthFile,JsonUtility.ToJson(truth,true));
                    manifest.truthFiles.Add(truthFile);
                }
                File.WriteAllText(folder+"/manifest.json",JsonUtility.ToJson(manifest,true));
                AssetDatabase.Refresh();
            }
            finally{EditorUtility.ClearProgressBar();}
            return folder;
        }

        [MenuItem("Tools/Graph Analyzer/Developer/Experiments/Generate Default Corpus",false,124)]
        public static void GenerateDefault()
        {
            var folder=Generate(20261014,DefaultScales(),Profiles);
            EditorUtility.DisplayDialog("Benchmark corpus",folder+"\nGenerated "+DefaultScales().Count*Profiles.Length+" labeled graphs. Run them in Tools > Graph Analyzer > Developer > Experiments > Labeled Benchmark. Do not execute these graphs in Play Mode.","OK");
        }

        // Implementation check (not an experiment): determinism, label integrity and catalogue coverage.
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Benchmark Generator Self-Check",false,160)]
        public static void SelfCheck()
        {
            int passed=0;Action<bool,string> check=(ok,label)=>{if(!ok)throw new Exception("FAILED: "+label);passed++;};
            var scale=new Scale("T",2,200);
            foreach(var profile in Profiles)
            {
                var a=Build("check_a",profile,scale,7);var b=Build("check_b",profile,scale,7);var c=Build("check_c",profile,scale,8);
                try
                {
                    check(Signature(a.asset)==Signature(b.asset),profile+": same seed gives same structure");
                    check(Signature(a.asset)!=Signature(c.asset),profile+": different seed changes fragment order");
                    check(a.g.units.Count>=scale.targetNodes,profile+": target size reached");
                    var truth=Truth(a,"check",profile,scale,7);
                    check(truth.defects.Count==KindNames(profile,true).Count()*scale.multiplicity,profile+": every defect kind injected multiplicity times");
                    check(truth.controls.Count==KindNames(profile,false).Count()*scale.multiplicity,profile+": every control kind injected multiplicity times");
                    check(truth.defects.All(d=>d.acceptedRules.Count>0 && d.nodeIds.Count>0),profile+": defects have rules and nodes");
                    var allIds=truth.defects.SelectMany(d=>d.nodeIds).Concat(truth.controls.SelectMany(x=>x.nodeIds)).ToList();
                    check(allIds.Count==allIds.Distinct().Count(),profile+": labels do not share nodes");
                    var units=new HashSet<string>(a.g.units.Select(u=>u.guid.ToString()));
                    check(allIds.All(units.Contains),profile+": labels reference root units");
                    a.asset.graph=a.asset.graph.CloneViaSerialization();
                    var report=UnityGraphReader.ReadAndAnalyze(new[]{a.asset});
                    check(report.complete,profile+": extraction complete");
                    check(BenchmarkEvaluation.ValidateTruth(new BenchmarkTruth{defects=truth.defects.Select(d=>{var x=JsonUtility.FromJson<BenchmarkDefect>(JsonUtility.ToJson(d));x.graphPath=report.graphs[0].path;return x;}).ToList()},report)==null,profile+": labels survive serialization");
                }
                finally{UnityEngine.Object.DestroyImmediate(a.asset);UnityEngine.Object.DestroyImmediate(b.asset);UnityEngine.Object.DestroyImmediate(c.asset);}
            }
            passed+=BenchmarkEvaluationTests.Run();
            Debug.Log("Benchmark generator: "+passed+" checks passed. These checks validate the generator and scoring, not analyzer accuracy.");
        }
    }
}
