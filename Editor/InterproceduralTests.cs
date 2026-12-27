using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace ThesisAnalyzer
{
    public static class InterproceduralTests
    {
        static Node N(GraphModel g,string id,string input=null,string output=null,bool root=false,bool boundary=false,string role=null)
        {var n=new Node{id=id,type="TestNode",entry=root,boundary=boundary,boundaryRole=role,executable=input!=null||output!=null};if(input!=null)n.controlInputs.Add(input);if(output!=null)n.controlOutputs.Add(output);if(input!=null&&output!=null)n.transitions.Add(new ControlTransition{input=input,output=output});g.nodes.Add(n);return n;}
        static void C(GraphModel g,string s,string sp,string t,string tp){g.edges.Add(new Edge{source=s,sourcePort=sp,target=t,targetPort=tp});}
        static void D(GraphModel g,string s,string sp,string t,string tp){g.edges.Add(new Edge{source=s,sourcePort=sp,target=t,targetPort=tp,data=true});}
        static Node Literal(GraphModel g,string id,float value){var n=N(g,id);n.valueOperation="literal";n.valueOutput="value";n.literalValue=ConstantValue.Number(value);return n;}
        static Node Setter(GraphModel g,string id,string name,string scope="graph")
        {var n=N(g,id,"assign","assigned");n.writesVariable=name;n.variableScope=scope;n.valueRequirements.Add(new ValueRequirement{input="value",destination="assign",destinationIsControl=true});return n;}
        static Node Getter(GraphModel g,string id,string name,string scope="graph")
        {var n=N(g,id);n.readsVariable=name;n.variableScope=scope;return n;}
        static AnalysisReport Build()
        {
            var r=new AnalysisReport();var p=new GraphModel{path="root",assetPath="root",hasControlPorts=true,variableOrderSupported=true};var c=new GraphModel{path="root/sub",assetPath="root",parentGraphPath="root",parentNodeId="sub",hasControlPorts=true,variableOrderSupported=true};r.graphs.Add(p);r.graphs.Add(c);
            N(p,"start",output:"go",root:true);var sub=N(p,"sub","enter","exit",true,true);sub.type="Unity.VisualScripting.SubgraphUnit";sub.subgraphCall=true;N(p,"after","in","out");C(p,"start","go","sub","enter");C(p,"sub","exit","after","in");
            N(c,"input",output:"enter",root:true,boundary:true,role:"input");N(c,"work","in","out");N(c,"output",input:"exit",root:true,boundary:true,role:"output");C(c,"input","enter","work","in");C(c,"work","out","output","exit");return r;
        }
        static bool Has(AnalysisReport r,string rule){InterproceduralAnalysis.Analyze(r);return r.findings.Any(f=>f.rule==rule);}
        static Node Divide(GraphModel g){var n=N(g,"divide");n.valueOperation="divide";n.valueOutput="value";n.operationInputs.AddRange(new[]{"a","b"});n.inputValues.Add(new InputValue{port="a",value=ConstantValue.Number(1)});return n;}
        static void Consume(GraphModel g,string consumer,string port="in"){g.nodes.First(n=>n.id==consumer).valueRequirements.Add(new ValueRequirement{input="value",destination=port,destinationIsControl=true});}
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Run Interprocedural Tests",false,154)]
        public static void Run()
        {
            int passed=0;Action<bool,string> check=(ok,label)=>{if(!ok)throw new Exception("Interprocedural: "+label);passed++;};
            var r=Build();check(!Has(r,"SG001"),"call and return linked");r.graphs[0].edges.RemoveAt(0);check(Has(r,"SG001")&&r.findings.Count(f=>f.rule=="SG001")==2,"uncalled body and return dead");
            r=Build();var p=r.graphs[0];var c=r.graphs[1];Literal(p,"zero",0);D(p,"zero","value","sub","amount");var divide=Divide(c);D(c,"input","amount","divide","b");D(c,"divide","value","work","value");Consume(c,"work");
            check(Has(r,"SG006")&&r.findings.First(f=>f.rule=="SG006").graphPath==c.path,"parent constant reaches child division");
            p.nodes.First(n=>n.id=="zero").literalValue=ConstantValue.Number(2);check(!Has(r,"SG006"),"changed parent constant reanalyzed");
            p.edges.RemoveAll(e=>e.data);p.nodes.First(n=>n.id=="sub").inputValues.Add(new InputValue{port="amount",value=ConstantValue.Number(0)});check(Has(r,"SG006"),"parent input default forwarded");
            N(p,"unknown");D(p,"unknown","value","sub","amount");check(!Has(r,"SG006"),"unknown connected producer overrides default");
            r=Build();p=r.graphs[0];c=r.graphs[1];Literal(c,"zero",0);D(c,"zero","value","output","answer");Divide(p);D(p,"sub","answer","divide","b");D(p,"divide","value","after","value");Consume(p,"after");check(Has(r,"SG006"),"child output reaches parent arithmetic");
            check(!r.findings.Any(f=>f.rule=="SG002"&&f.nodeIds.Contains("zero")),"used child output is live");
            p.edges.RemoveAll(e=>e.data);check(Has(r,"SG002")&&r.findings.Any(f=>f.nodeIds.Contains("zero")),"unused child output producer is unused");
            r=Build();p=r.graphs[0];c=r.graphs[1];var read=Getter(p,"read","health");D(p,"read","value","sub","amount");D(c,"input","amount","work","value");Consume(c,"work");
            check(Has(r,"SG008"),"parent variable read demanded inside child");var f=r.findings.First(x=>x.rule=="SG008");check(f.relatedLocations.Select(l=>l.graphPath).Distinct().Count()==2,"cross-graph affected node locations");check(f.crossGraphEvidence.Any(l=>l.graphPath==c.path),"cross-graph path evidence retained");
            p.initializedVariables.Add("health");check(!Has(r,"SG008"),"parent graph default suppresses only correct scope");p.initializedVariables.Clear();
            Setter(c,"write","health");c.edges.RemoveAll(e=>!e.data&&e.source=="input");C(c,"input","enter","write","assign");C(c,"write","assigned","work","in");check(Has(r,"SG008"),"child Graph write cannot initialize parent Graph variable");
            read.variableScope="flow";c.nodes.First(n=>n.id=="write").variableScope="flow";check(!Has(r,"SG008"),"child Flow write precedes lazy parent getter consumption");
            r=Build();p=r.graphs[0];c=r.graphs[1];Setter(c,"write","health","flow");c.edges.RemoveAll(e=>!e.data);C(c,"input","enter","write","assign");C(c,"write","assigned","output","exit");Getter(p,"read","health","flow");D(p,"read","value","after","value");Consume(p,"after");check(!Has(r,"SG008"),"Flow write survives return");
            c.edges.RemoveAll(e=>e.source=="input");C(c,"input","enter","output","exit");check(Has(r,"SG008"),"bypass of child write remains unsafe");
            r=Build();p=r.graphs[0];c=r.graphs[1];Getter(c,"read","health");D(c,"read","value","work","value");Consume(c,"work");p.initializedVariables.Add("health");check(Has(r,"SG008"),"parent declaration does not initialize child Graph scope");c.initializedVariables.Add("health");check(!Has(r,"SG008"),"child declaration recognized");
            r=Build();p=r.graphs[0];c=r.graphs[1];var nil=N(p,"nil");nil.valueOperation="literal";nil.valueOutput="value";nil.literalValue=ConstantValue.Null();D(p,"nil","value","sub","target");D(c,"input","target","work","target");c.nodes.First(n=>n.id=="work").dereferenceInput="target";check(Has(r,"SG013"),"null value across boundary");
            r=Build();p=r.graphs[0];c=r.graphs[1];p.nodes[0].frameEvent=true;c.nodes.First(n=>n.id=="work").expensiveReason="Find lookup";check(Has(r,"SG015"),"Update context crosses call");p.nodes[0].frameEvent=false;check(!Has(r,"SG015"),"Start not mistaken for Update across call");
            r=Build();p=r.graphs[0];c=r.graphs[1];Setter(p,"first","x","flow");p.edges.RemoveAll(e=>e.source=="start");C(p,"start","go","first","assign");C(p,"first","assigned","sub","enter");Setter(c,"second","x","flow");c.edges.RemoveAll(e=>!e.data);C(c,"input","enter","second","assign");C(c,"second","assigned","output","exit");check(Has(r,"SG009"),"dead store crosses subgraph call");
            c.nodes.First(n=>n.id=="second").variableScope="graph";check(!Has(r,"SG009"),"distinct variable scopes do not overwrite");
            r=Build();p=r.graphs[0];c=r.graphs[1];Divide(c);D(c,"input","missing","divide","b");D(c,"divide","value","work","value");Consume(c,"work");check(Has(r,"SG005"),"demanded missing boundary input reported");
            p.nodes.First(n=>n.id=="sub").suppliedValueInputs.Add("missing");check(!Has(r,"SG005"),"unsupported but supplied default is not missing");
            r=Build();p=r.graphs[0];c=r.graphs[1];D(p,"sub","answer","sub","amount");D(c,"input","amount","output","answer");D(p,"sub","answer","after","value");Consume(p,"after");Has(r,"SG006");check(!r.complete&&r.coverageNotes.Any(n=>n.Contains("Cyclic boundary")),"boundary value recursion terminates as incomplete");
            r=Build();c=r.graphs[1];c.variableOrderSupported=false;Getter(c,"read","x");D(c,"read","value","work","value");Consume(c,"work");check(!Has(r,"SG008")&&r.coverageNotes.Any(n=>n.Contains("SG008/SG009 skipped")),"unknown side effects gate variable proof");
            r=Build();p=r.graphs[0];c=r.graphs[1];var sub=p.nodes.First(n=>n.id=="sub");Literal(p,"zero",0);D(p,"zero","value","sub","amount");Divide(c);D(c,"input","amount","divide","b");D(c,"divide","value","work","value");Consume(c,"work");
            var sibling=new GraphModel{path="root/sibling",assetPath="root",parentGraphPath="root",parentNodeId="sibling",hasControlPorts=true,variableOrderSupported=true};r.graphs.Add(sibling);N(p,"sibling","enter","exit",true,true);N(p,"event2",output:"go",root:true);C(p,"event2","go","sibling","enter");Literal(p,"two",2);D(p,"two","value","sibling","amount");N(sibling,"input",output:"enter",root:true,boundary:true,role:"input");N(sibling,"work","in","out");C(sibling,"input","enter","work","in");Divide(sibling);D(sibling,"input","amount","divide","b");D(sibling,"divide","value","work","value");Consume(sibling,"work");
            check(Has(r,"SG006")&&r.findings.Count(x=>x.rule=="SG006")==1,"same GUID different instance values isolated");check(sub.entry&&sub.transitions.Count==1,"composition does not mutate source graph");
            var deep=new GraphModel{path="root/sub/deep",assetPath="root",parentGraphPath=c.path,parentNodeId="deep",hasControlPorts=true,variableOrderSupported=true};r.graphs.Add(deep);N(c,"deep","enter","exit",true,true);N(deep,"input",output:"enter",root:true,boundary:true,role:"input");N(deep,"work","in","out");N(deep,"output",input:"exit",boundary:true,role:"output");C(deep,"input","enter","work","in");C(deep,"work","out","output","exit");Divide(deep);D(deep,"input","amount","divide","b");D(deep,"divide","value","work","value");Consume(deep,"work");D(c,"input","amount","deep","amount");c.edges.RemoveAll(e=>!e.data&&e.source=="input");C(c,"input","enter","deep","enter");C(c,"deep","exit","work","in");
            check(Has(r,"SG006")&&r.findings.Any(x=>x.rule=="SG006"&&x.graphPath==deep.path),"two levels of argument forwarding");
            r=Build();p=r.graphs[0];c=r.graphs[1];var flag=N(p,"flag");flag.valueOperation="literal";flag.valueOutput="value";flag.literalValue=ConstantValue.Bool(false);D(p,"flag","value","sub","condition");var branch=N(c,"branch","in","yes");branch.controlOutputs.Add("no");branch.transitions.Add(new ControlTransition{input="in",output="no"});branch.branchCondition="condition";branch.trueOutput="yes";branch.falseOutput="no";D(c,"input","condition","branch","condition");c.edges.RemoveAll(e=>!e.data);C(c,"input","enter","branch","in");C(c,"branch","yes","work","in");
            check(Has(r,"SG010")&&Has(r,"SG011"),"parent Boolean specializes child branch");
            r=Build();p=r.graphs[0];c=r.graphs[1];Literal(c,"zero",0);D(c,"zero","value","output","answer");Divide(p);D(p,"sub","answer","divide","b");D(p,"divide","value","after","value");Consume(p,"after");p.edges.RemoveAll(e=>!e.data);C(p,"start","go","after","in");check(Has(r,"SG006"),"lazy child result works without a control call");
            r=Build();p=r.graphs[0];c=r.graphs[1];var name=N(p,"name");name.valueOperation="literal";name.valueOutput="value";name.literalValue=ConstantValue.Text("health");name.valueOutputTypes.Add(new ValuePortType{port="value",type="System.String"});D(p,"name","value","sub","variable");sub=p.nodes.First(n=>n.id=="sub");sub.valueInputTypes.Add(new ValuePortType{port="variable",type="System.String"});read=Getter(c,"read","placeholder");read.readsVariableUnit=true;read.variableNamePort="name";D(c,"input","variable","read","name");D(c,"read","value","work","value");Consume(c,"work");
            check(Has(r,"SG008")&&r.findings.Any(x=>x.rule=="SG008"&&x.message.Contains("health")),"constant variable name forwarded across boundary");
            name.literalValue=null;check(!Has(r,"SG008")&&r.coverageNotes.Any(x=>x.Contains("name remains dynamic")),"unresolved boundary name disables variable proof");
            r=Build();p=r.graphs[0];c=r.graphs[1];var literal=Literal(p,"zero",0);literal.valueOutputTypes.Add(new ValuePortType{port="value",type="System.Single"});sub=p.nodes.First(n=>n.id=="sub");sub.valueInputTypes.Add(new ValuePortType{port="amount",type="System.Int32"});D(p,"zero","value","sub","amount");Divide(c);D(c,"input","amount","divide","b");D(c,"divide","value","work","value");Consume(c,"work");
            check(!Has(r,"SG006")&&r.coverageNotes.Any(x=>x.Contains("Boundary conversion")),"unsupported boundary conversion not folded as identity");sub.valueInputTypes[0].type="System.Single";check(Has(r,"SG006"),"same-type forwarding preserves constant");
            r=Build();p=r.graphs[0];c=r.graphs[1];Getter(p,"read","health");D(p,"read","value","sub","amount");D(c,"input","amount","work","value");Consume(c,"work");Has(r,"SG008");f=r.findings.First(x=>x.rule=="SG008");var view=FindingView.ForGraph(new[]{f},c.path).Single();
            check(view.nodeIds.Contains("work")&&view.graphPath==c.path,"related graph view selects its own node");check(f.graphPath==p.path&&f.nodeIds.SequenceEqual(new[]{"read"}),"graph view does not mutate original issue");
            var outer="Assets/Navigation.asset";var container=Guid.NewGuid().ToString();var inner=Guid.NewGuid().ToString();
            var nested=new Finding{graphPath=outer+"/"+container+"/"+inner};nested.nodeIds.Add("divide");
            nested.relatedLocations.Add(new FindingLocation{assetPath=outer,graphPath=nested.graphPath,nodeId="divide"});
            nested.crossGraphEvidence.Add(new FindingLocation{assetPath=outer,graphPath=outer,nodeId="zero"});
            var navigation=FindingView.NavigationLocations(nested).ToArray();
            check(FindingView.ForGraph(new[]{nested},outer).Single().nodeIds.OrderBy(x=>x).SequenceEqual(new[]{"zero",container}.OrderBy(x=>x)),"parent selects literal and its own container");
            check(navigation.Any(l=>l.graphPath==outer+"/"+container&&l.nodeId==inner),"intermediate graph selects next container");
            check(!navigation.Any(l=>l.graphPath==outer&&l.nodeId=="divide"),"child node never selected in parent");
            check(nested.relatedLocations.Count==1&&nested.crossGraphEvidence.Count==1&&nested.nodeIds.Count==1,"navigation leaves diagnostic evidence unchanged");
            check(!FindingView.ForGraph(new[]{nested},"Assets/Navigation.asset-other").Any(),"unrelated graph is excluded");
            Debug.Log("Interprocedural tests: "+passed+" passed.");
        }
    }
}
