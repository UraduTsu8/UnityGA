using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;
namespace ThesisAnalyzer
{
    // Checks for the 0.17 extensions: local effect barriers instead of the all-or-nothing
    // SG008/SG009 gate, the UnityEngine member whitelist, Object-scope (self) variables,
    // integer constants with Generic arithmetic, and the shared analysis indexes.
    public static class Release017Tests
    {
        static Node Exec(GraphModel g,string id,string input="in",string output="out")
        {
            var n=new Node{id=id,executable=true};
            if(input!=null)n.controlInputs.Add(input);if(output!=null)n.controlOutputs.Add(output);
            if(input!=null&&output!=null)n.transitions.Add(new ControlTransition{input=input,output=output});
            g.nodes.Add(n);return n;
        }
        static Node Setter(GraphModel g,string id,string variable,string scope="graph")
        {
            var n=Exec(g,id,"assign","assigned");n.writesVariable=variable;n.variableScope=scope;
            n.valueRequirements.Add(new ValueRequirement{input="input",destination="assign",destinationIsControl=true});return n;
        }
        static Node Value(GraphModel g,string id,ConstantValue literal=null)
        {
            var n=new Node{id=id};if(literal!=null){n.valueOperation="literal";n.valueOutput="value";n.literalValue=literal;}
            g.nodes.Add(n);return n;
        }
        static Node Operation(GraphModel g,string id,string operation,bool generic,string a="a",string b="b")
        {
            var n=Value(g,id);n.valueOperation=operation;n.valueOutput="value";n.genericOperation=generic;n.operationInputs.AddRange(new[]{a,b});
            n.valueRequirements.Add(new ValueRequirement{input=a,destination="value"});n.valueRequirements.Add(new ValueRequirement{input=b,destination="value"});return n;
        }
        static void C(GraphModel g,string s,string sp,string t,string tp){g.edges.Add(new Edge{source=s,sourcePort=sp,target=t,targetPort=tp});}
        static void D(GraphModel g,string s,string t,string tp,string sp="value"){g.edges.Add(new Edge{source=s,sourcePort=sp,target=t,targetPort=tp,data=true});}
        static GraphModel Graph(){return new GraphModel{path="test",assetPath="test",hasControlPorts=true,variableOrderSupported=true};}
        static Node Event(GraphModel g){var e=Exec(g,"event",null,"go");e.entry=true;return e;}
        static int Count(List<Finding> findings,string rule){return findings.Count(f=>f.rule==rule);}

        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Run 0.17 Tests",false,151)]
        static void RunMenu(){Run();}
        public static int Run()
        {
            int passed=0;Action<bool,string> check=(ok,label)=>{if(!ok)throw new Exception("0.17: "+label);passed++;};

            // 1. SG008: an unmodeled unit is a local barrier, not a graph-wide switch.
            Func<bool,bool,GraphModel> order=(barrierOnPath,barrierElsewhere)=>
            {
                var g=Graph();Event(g);var mid=Exec(g,"mid");var sink=Setter(g,"sink","score");Value(g,"read").readsVariable="health";
                C(g,"event","go","mid","in");C(g,"mid","out","sink","assign");D(g,"read","sink","input");
                mid.unknownEffects=barrierOnPath;
                if(barrierElsewhere){var other=Exec(g,"other");other.unknownEffects=true;}
                return g;
            };
            check(VariableOrderAnalysis.Analyze(order(false,false)).Count==1,"modeled path reports read before write");
            check(VariableOrderAnalysis.Analyze(order(true,false)).Count==0,"unknown unit on the only path may assign: no SG008");
            check(VariableOrderAnalysis.Analyze(order(false,true)).Count==1,"unknown unit elsewhere does not disable the graph");
            var lazy=order(false,false);var opaque=Operation(lazy,"opaque","add",false);opaque.unknownEffects=true;
            D(lazy,"opaque","sink","input");
            check(VariableOrderAnalysis.Analyze(lazy).Count==0,"lazily evaluated unknown value unit in the consumer blocks the proof");
            var unknownConsumer=order(false,false);unknownConsumer.nodes.First(n=>n.id=="sink").unknownEffects=true;
            check(VariableOrderAnalysis.Analyze(unknownConsumer).Count==1,"an unknown consumer still reads its inputs first");

            // 2. SG009 (direct chain and branch fixed point) with unknown units.
            var chain=Graph();Setter(chain,"a","score");Setter(chain,"b","score");C(chain,"a","assigned","b","assign");
            var reachedAll=new HashSet<string>{"a","b","event","branch","w1","w2","call","first"};
            check(RedundantAssignmentAnalysis.Analyze(chain,reachedAll).Count==1,"direct overwrite still found");
            var u=Value(chain,"call");u.unknownEffects=true;D(chain,"call","b","input");
            check(RedundantAssignmentAnalysis.Analyze(chain,reachedAll).Count==0,"unknown unit in the replacement value counts as observation");
            Func<bool,GraphModel> branchy=withCall=>
            {
                var g=Graph();Event(g);Setter(g,"first","score");var br=Exec(g,"branch","enter","true");br.controlOutputs.Add("false");
                br.transitions.Add(new ControlTransition{input="enter",output="false"});br.branchCondition="condition";br.trueOutput="true";br.falseOutput="false";
                Setter(g,"w1","score");Setter(g,"w2","score");
                C(g,"event","go","first","assign");C(g,"first","assigned","branch","enter");C(g,"branch","false","w2","assign");
                if(withCall){var call=Exec(g,"call");call.unknownEffects=true;C(g,"branch","true","call","in");C(g,"call","out","w1","assign");}
                else C(g,"branch","true","w1","assign");
                return g;
            };
            check(Count(BranchDeadStoreAnalysis.Analyze(branchy(false),reachedAll),"SG009")==1,"all branches overwrite");
            check(Count(BranchDeadStoreAnalysis.Analyze(branchy(true),reachedAll),"SG009")==0,"unknown call on one branch prevents proof");

            // 3. Integer constants and Generic arithmetic.
            Func<ConstantValue,ConstantValue,string,bool,GraphModel> arithmetic=(x,y,op,generic)=>
            {
                var g=Graph();Event(g);var use=Exec(g,"use");C(g,"event","go","use","in");
                Value(g,"x",x);Value(g,"y",y);Operation(g,"op",op,generic);D(g,"x","op","a");D(g,"y","op","b");D(g,"op","use","value");
                use.valueRequirements.Add(new ValueRequirement{input="value",destination="in",destinationIsControl=true});return g;
            };
            Func<GraphModel,ConstantValue> result=g=>{var v=new ValueFlowAnalysis(g);v.outputs.TryGetValue(ValueFlowAnalysis.Key("op","value"),out var r);return r;};
            var r1=result(arithmetic(ConstantValue.Int(7),ConstantValue.Int(2),"divide",true));
            check(r1!=null&&r1.kind=="int"&&r1.integer==3,"Generic int division truncates");
            var r2=result(arithmetic(ConstantValue.Int(7),ConstantValue.Int(2),"divide",false));
            check(r2!=null&&r2.kind=="float"&&r2.number==3.5f,"Scalar unit converts int inputs to float");
            var r3=result(arithmetic(ConstantValue.Int(1),ConstantValue.Number(0.5f),"add",true));
            check(r3!=null&&r3.kind=="float"&&r3.number==1.5f,"int + float promotes to float");
            var r4=result(arithmetic(ConstantValue.Int(int.MaxValue),ConstantValue.Int(1),"add",true));
            check(r4!=null&&r4.kind=="int"&&r4.integer==int.MinValue,"int addition wraps like unchecked C#");
            check(result(arithmetic(ConstantValue.Int(5),ConstantValue.Int(0),"modulo",true))==null,"int modulo by zero produces no value");
            var zero=StructuralAnalyzer.Analyze(arithmetic(ConstantValue.Int(10),ConstantValue.Int(0),"divide",true));
            check(zero.Any(f=>f.rule=="SG006"&&f.message.Contains("DivideByZeroException"))&&Count(zero,"SG012")==0,"Generic int division by zero is SG006 (exception), not SG012");
            var modZero=StructuralAnalyzer.Analyze(arithmetic(ConstantValue.Int(10),ConstantValue.Int(0),"modulo",true));
            check(Count(modZero,"SG006")==1,"Generic int modulo by zero is SG006");
            var scalarZero=StructuralAnalyzer.Analyze(arithmetic(ConstantValue.Number(1),ConstantValue.Int(0),"divide",false));
            check(scalarZero.Any(f=>f.rule=="SG006"&&f.message.Contains("Floating-point")),"int zero into Scalar Divide is a float division by zero");
            check(Count(StructuralAnalyzer.Analyze(arithmetic(ConstantValue.Int(10),ConstantValue.Int(2),"divide",true)),"SG006")==0,"nonzero int divisor accepted");
            check(Count(StructuralAnalyzer.Analyze(arithmetic(ConstantValue.Int(4),ConstantValue.Int(0),"add",true)),"SG014")==1,"int zero is an identity operand");
            var less=result(arithmetic(ConstantValue.Int(2),ConstantValue.Int(3),"less",true));
            check(less!=null&&less.kind=="bool"&&less.boolean,"Generic int comparison");
            var eq=result(arithmetic(ConstantValue.Text("Player"),ConstantValue.Text("Player"),"equal",true));
            check(eq!=null&&eq.boolean,"Generic string equality");
            var approx=result(arithmetic(ConstantValue.Number(0.1f+0.2f),ConstantValue.Number(0.3f),"approxEqual",false));
            check(approx!=null&&approx.boolean,"numeric Equal follows Mathf.Approximately");
            check(result(arithmetic(ConstantValue.Text("a"),ConstantValue.Int(1),"equal",true))==null,"mixed-kind equality stays unknown");

            // 4. Object-scope (self) variables across the expanded asset model.
            Func<string,AnalysisReport> objects=secondScope=>
            {
                var r=new AnalysisReport();var g=Graph();r.graphs.Add(g);Event(g);Setter(g,"s1","hp","object");Setter(g,"s2","hp",secondScope);
                C(g,"event","go","s1","assign");C(g,"s1","assigned","s2","assign");
                var use=Setter(g,"use","log");var get=Value(g,"get");get.readsVariable="lives";get.variableScope="object";
                C(g,"s2","assigned","use","assign");D(g,"get","use","input");
                InterproceduralAnalysis.Analyze(r);return r;
            };
            var objectReport=objects("object");
            check(objectReport.findings.Any(f=>f.rule=="SG009"),"Object(self) variable overwrite is SG009");
            check(!objectReport.findings.Any(f=>f.rule=="SG008"),"Object variables may be declared on the Variables component: no SG008");
            check(!objects("graph").findings.Any(f=>f.rule=="SG009"),"Object and Graph variables with the same name are distinct");

            // 5. Unexpanded Subgraph is a local barrier instead of disabling the asset tree.
            var tree=new AnalysisReport();var root=Graph();tree.graphs.Add(root);Event(root);
            var sub=Exec(root,"sub","enter","exit");sub.type="Unity.VisualScripting.SubgraphUnit";sub.subgraphCall=true;
            Setter(root,"a","score");Setter(root,"b","score");Setter(root,"sink","x");Value(root,"read").readsVariable="health";
            C(root,"event","go","a","assign");C(root,"a","assigned","b","assign");C(root,"b","assigned","sub","enter");C(root,"sub","exit","sink","assign");D(root,"read","sink","input");
            InterproceduralAnalysis.Analyze(tree);
            check(tree.findings.Any(f=>f.rule=="SG009"),"overwrite away from the unexpanded Subgraph is still analyzed");
            check(!tree.findings.Any(f=>f.rule=="SG008"),"read after the unexpanded Subgraph is not reported (it may assign)");
            check(tree.coverageNotes.Any(n=>n.Contains("barrier")),"barrier is documented in coverage notes");

            // 6. Shared indexes return the same answers as the original per-query search.
            var shared=arithmetic(ConstantValue.Int(1),ConstantValue.Int(2),"add",true);var index=new ValueConsumers.Index(shared);
            check(index.Find("op","value").SetEquals(ValueConsumers.Find(shared,"op","value")),"value-consumer index equals direct search");
            check(index.Find("x","value").SetEquals(ValueConsumers.Find(shared,"x","value")),"transitive consumers equal");
            var flow=new ControlFlowIndex(shared);var compiled=flow.Compile();
            check(compiled.ports.Length==flow.edges.Count && compiled.ports.Where((p,i)=>compiled.isInput[i]).All(p=>p.Contains(":in:")),"compiled control index preserves ports");
            check(compiled.roots.Length==flow.roots.Distinct().Count(),"compiled roots");

            Debug.Log("0.17 tests: "+passed+" passed.");
            return passed;
        }

        // Serialized stock-unit checks for the reader (whitelist, Object scope, Generic ints).
        sealed class G
        {
            public readonly ScriptGraphAsset asset;public readonly FlowGraph graph;float x;
            public G(string name){asset=ScriptableObject.CreateInstance<ScriptGraphAsset>();asset.name=name;asset.graph=graph=new FlowGraph();}
            public T Add<T>(T unit) where T:Unit{unit.position=new Vector2(x+=260,0);graph.units.Add(unit);unit.EnsureDefined();if(unit.failedToDefine)throw new Exception(unit.GetType().Name+" failed to define");return unit;}
            public void C(ControlOutput a,ControlInput b){graph.controlConnections.Add(new ControlConnection(a,b));}
            public void D(ValueOutput a,ValueInput b){b.Disconnect();graph.valueConnections.Add(new ValueConnection(a,b));}
            public SetVariable Set(VariableKind kind,string name,ValueOutput value){var s=Add(new SetVariable{kind=kind});s.defaultValues[s.name.key]=name;D(value??Add(new Literal(typeof(float),0f)).output,s.input);return s;}
            public GetVariable Get(VariableKind kind,string name){var s=Add(new GetVariable{kind=kind});s.defaultValues[s.name.key]=name;return s;}
            public InvokeMember Log(){var log=Add(new InvokeMember(new Member(typeof(Debug),typeof(Debug).GetMethod("Log",new[]{typeof(object)}))));D(Add(new Literal(typeof(string),"tick")).output,log.inputParameters[0]);return log;}
            public InvokeMember SetActive(){return Add(new InvokeMember(new Member(typeof(GameObject),typeof(GameObject).GetMethod("SetActive",new[]{typeof(bool)}))));}
            public InvokeMember Find(){var f=Add(new InvokeMember(new Member(typeof(GameObject),typeof(GameObject).GetMethod("Find",new[]{typeof(string)}))));f.defaultValues[f.inputParameters[0].key]="Target";return f;}
            public AnalysisReport Analyze(){asset.graph=asset.graph.CloneViaSerialization();return UnityGraphReader.ReadAndAnalyze(new[]{asset});}
        }
        static AnalysisReport ReadBeforeWriteAround(Func<G,InvokeMember> call)
        {
            var g=new G("ReadBeforeWriteAround");g.graph.variables.Set("v",0f);
            var start=g.Add(new Start());var invoke=call(g);var use=g.Set(VariableKind.Graph,"v",g.Get(VariableKind.Graph,"u").value);var write=g.Set(VariableKind.Graph,"u",null);
            g.C(start.trigger,invoke.enter);g.C(invoke.exit,use.assign);g.C(use.assigned,write.assign);
            try{return g.Analyze();}finally{UnityEngine.Object.DestroyImmediate(g.asset);}
        }
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Validate 0.17 Stock-Unit Cases",false,171)]
        static void ValidateUnitsMenu(){ValidateUnits();}
        public static int ValidateUnits()
        {
            int passed=0;Action<bool,string> check=(ok,label)=>{if(!ok)throw new Exception("0.17 units: "+label);passed++;};
            var probe=new G("probe");
            try
            {
                check(UnitSemanticsReader.SafeForVariables(probe.Log()),"Debug.Log is whitelisted");
                check(!UnitSemanticsReader.SafeForVariables(probe.SetActive()),"GameObject.SetActive can run OnEnable: unknown effect");
                check(UnitSemanticsReader.SafeForVariables(probe.Add(new GetMember(new Member(typeof(Transform),typeof(Transform).GetProperty("position"))))),"Transform.position is whitelisted");
                check(UnitSemanticsReader.SafeForVariables(probe.Get(VariableKind.Scene,"level")),"Scene variables are separate storage");
                var self=probe.Set(VariableKind.Object,"hp",null);
                check(UnitSemanticsReader.ObjectSelf(self)&&UnitSemanticsReader.SafeForVariables(self),"Object variable with default target is self");
                var other=probe.Set(VariableKind.Object,"hp",null);probe.D(probe.Find().result,other.valueInputs.First(p=>p.key=="object"));
                check(!UnitSemanticsReader.ObjectSelf(other)&&!UnitSemanticsReader.SafeForVariables(other),"Object variable of another object may alias self");
            }
            finally{UnityEngine.Object.DestroyImmediate(probe.asset);}

            var whitelisted=ReadBeforeWriteAround(g=>g.Log());
            check(whitelisted.complete && whitelisted.findings.Any(f=>f.rule=="SG008"),"read before write is found across a whitelisted call");
            var blocked=ReadBeforeWriteAround(g=>g.SetActive());
            check(blocked.complete && !blocked.findings.Any(f=>f.rule=="SG008") && blocked.coverageNotes.Any(n=>n.Contains("local barriers")),"SetActive is a documented barrier");

            var objects=new G("ObjectOverwrite");
            try
            {
                var start=objects.Add(new Start());var a=objects.Set(VariableKind.Object,"hp",objects.Add(new Literal(typeof(float),1f)).output);
                var b=objects.Set(VariableKind.Object,"hp",objects.Add(new Literal(typeof(float),2f)).output);objects.C(start.trigger,a.assign);objects.C(a.assigned,b.assign);
                // An unrelated Custom Event trigger used to disable SG008/SG009 for the whole asset.
                var trigger=objects.Add(new TriggerCustomEvent{argumentCount=0});trigger.defaultValues[trigger.name.key]="elsewhere";
                var report=objects.Analyze();
                check(report.complete && report.findings.Any(f=>f.rule=="SG009" && f.message.Contains("Object/hp")),"Object(self) overwrite found despite an unrelated unknown unit");
            }
            finally{UnityEngine.Object.DestroyImmediate(objects.asset);}

            foreach(var divisor in new[]{0,2})
            {
                var g=new G("GenericDivide"+divisor);g.graph.variables.Set("v",0);
                try
                {
                    var start=g.Add(new Start());var divide=g.Add(new GenericDivide());
                    g.D(g.Add(new Literal(typeof(int),10)).output,divide.dividend);g.D(g.Add(new Literal(typeof(int),divisor)).output,divide.divisor);
                    var set=g.Set(VariableKind.Graph,"v",divide.quotient);g.C(start.trigger,set.assign);
                    var report=g.Analyze();
                    bool found=report.findings.Any(f=>f.rule=="SG006" && f.message.Contains("DivideByZeroException"));
                    check(report.complete && found==(divisor==0),"Generic int divisor "+divisor);
                }
                finally{UnityEngine.Object.DestroyImmediate(g.asset);}
            }
            Debug.Log("0.17 stock-unit cases: "+passed+" passed.");
            return passed;
        }
    }
}
