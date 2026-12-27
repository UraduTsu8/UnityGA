using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;

namespace ThesisAnalyzer
{
    public static class UnityGraphReader
    {
        public static AnalysisReport ReadAndAnalyze(IEnumerable<ScriptGraphAsset> assets)
        {
            var report=new AnalysisReport {utc=DateTime.UtcNow.ToString("O"), unityVersion=Application.unityVersion};
            var package=UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(FlowGraph).Assembly);
            report.visualScriptingVersion=package == null ? "unknown" : package.version;
            var clock=Stopwatch.StartNew();
            foreach(var asset in assets.Where(a => a != null).Distinct().OrderBy(a => AssetDatabase.GetAssetPath(a), StringComparer.Ordinal))
            {
                var path=AssetDatabase.GetAssetPath(asset);
                Visit(asset.graph,path,path,new HashSet<FlowGraph>(),report,0);
            }
            report.extractionMs=clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            InterproceduralAnalysis.Analyze(report);
            foreach(var graph in report.graphs)
                foreach(var note in graph.semanticNotes)
                    if(!report.coverageNotes.Contains(graph.path+": "+note))report.coverageNotes.Add(graph.path+": "+note);
            report.analysisMs=clock.Elapsed.TotalMilliseconds;
            return report;
        }
        static string ConstantName(UnifiedVariableUnit unit)
        {
            object value=null;
            if(!unit.name.hasValidConnection)unit.defaultValues.TryGetValue(unit.name.key,out value);
            else if(unit.name.connection.source.unit is Literal literal)value=literal.value;
            return value is string name && !string.IsNullOrEmpty(name)?name:null;
        }
        // Tracked variable scopes: Graph, Flow and Object variables of the graph's own GameObject.
        // Scene/Application/Saved variables and other objects' variables are not tracked.
        static string TrackedScope(UnifiedVariableUnit unit)
        {
            if(unit.kind==VariableKind.Graph)return "graph";
            if(unit.kind==VariableKind.Flow)return "flow";
            if(unit.kind==VariableKind.Object && UnitSemanticsReader.ObjectSelf(unit))return "object";
            return null;
        }
        static bool Number(object value,out float number)
        {
            number=0;
            if(value is float f){number=f;return true;}
            if(value is int i){number=i;return true;}
            return false;
        }
        static void Numeric(Node node,IUnit unit,string operation,string output,params ValueInput[] inputs)
        {
            node.numericOperation=operation;node.numericOutput=output;
            foreach(var input in inputs)
            {
                var item=new NumericInput{port=input.key};
                if(!input.hasValidConnection && unit.defaultValues.TryGetValue(input.key,out var value) && Number(value,out var number))
                {item.hasConstant=true;item.constant=number;}
                node.numericInputs.Add(item);
            }
        }
        static void Note(AnalysisReport report,string message)
        {
            report.complete=false;
            report.coverageNotes.Add(message);
        }
        static void Visit(FlowGraph graph,string path,string assetPath,HashSet<FlowGraph> ancestors,AnalysisReport report,int depth,string parentGraphPath=null,string parentNodeId=null)
        {
            if(graph == null) {Note(report,path+": missing graph."); return;}
            if(depth>64) {Note(report,path+": nesting depth limit 64 exceeded."); return;}
            if(!ancestors.Add(graph)) {Note(report,path+": recursive graph reference; branch not expanded."); return;}
            try
            {
                var model=new GraphModel {path=path,assetPath=assetPath,parentGraphPath=parentGraphPath,parentNodeId=parentNodeId,hasControlPorts=true,variableOrderSupported=true};
                model.initializedVariables.AddRange(graph.variables.Select(v=>v.name));
                int barriers=0;
                // No Flow invocation. EnsureDefined populates port definitions as the editor does.
                foreach(var unit in graph.units)
                {
                    unit.EnsureDefined();
                    if(unit.failedToDefine) {model.variableOrderSupported=false;Note(report,path+"/"+unit.guid+": unit failed to define.");}
                    var boundary=unit is GraphInput || unit is GraphOutput || unit is INesterUnit;
                    var node = new Node {id=unit.guid.ToString(),type=unit.GetType().FullName,
                        entry=unit is IEventUnit || unit.isControlRoot || unit is GraphInput,
                        boundary=boundary,boundaryRole=unit is GraphInput?"input":unit is GraphOutput?"output":null, executable=unit.controlInputs.Count>0 || unit.controlOutputs.Count>0,
                        x=unit.position.x,y=unit.position.y};
                    node.suppliedValueInputs.AddRange(unit.valueInputs.Where(p => p.hasDefaultValue).Select(p => p.key));
                    node.valueInputTypes.AddRange(unit.valueInputs.Select(p=>new ValuePortType{port=p.key,type=p.type.FullName}));
                    node.valueOutputTypes.AddRange(unit.valueOutputs.Select(p=>new ValuePortType{port=p.key,type=p.type.FullName}));
                    node.valueInputs.AddRange(unit.valueInputs.Select(p => p.key));
                    node.valueOutputs.AddRange(unit.valueOutputs.Select(p => p.key));
                    node.controlInputs.AddRange(unit.controlInputs.Select(p => p.key));
                    node.controlOutputs.AddRange(unit.controlOutputs.Select(p => p.key));
                    foreach (var relation in unit.relations)
                        if (relation.source is ControlInput input && relation.destination is ControlOutput output)
                            node.transitions.Add(new ControlTransition {input=input.key, output=output.key});
                    // Unknown input semantics and nested units remain over-approximated.
                    var approximated = false;
                    foreach (var inputKey in node.controlInputs)
                        if (unit is INesterUnit || !node.transitions.Any(t => t.input == inputKey))
                        {
                            foreach (var outputKey in node.controlOutputs)
                                if (!node.transitions.Any(t => t.input == inputKey && t.output == outputKey))
                                    node.transitions.Add(new ControlTransition {input=inputKey,output=outputKey});
                            approximated |= node.controlOutputs.Count > 0;
                        }
                    if (approximated)
                        report.coverageNotes.Add(path+"/"+unit.guid+": control input uses all-output fallback (missing succession or nested unit).");
                    foreach(var relation in unit.relations)
                        if(relation.source is ValueInput required && !required.hasValidConnection && !required.hasDefaultValue
                            && !node.missingRequiredInputs.Contains(required.key)) node.missingRequiredInputs.Add(required.key);
                    if(unit is Literal scalarLiteral && Number(scalarLiteral.value,out var scalar))
                    {node.numericOperation="literal";node.numericOutput=scalarLiteral.output.key;node.numericLiteral=scalar;}
                    if(unit is ScalarSubtract subtraction)Numeric(node,unit,"subtract",subtraction.difference.key,subtraction.minuend,subtraction.subtrahend);
                    if(unit is ScalarMultiply multiplication)Numeric(node,unit,"multiply",multiplication.product.key,multiplication.a,multiplication.b);
                    if(unit is ScalarDivide division)
                    {
                        Numeric(node,unit,"divide",division.quotient.key,division.dividend,division.divisor);
                        object value=null;
                        if(!division.divisor.hasValidConnection) unit.defaultValues.TryGetValue(division.divisor.key,out value);
                        else if(division.divisor.connection.source.unit is Literal literal) value=literal.value;
                        node.zeroDivisor=Number(value,out var number) && number==0f;
                    }
                    if(unit is If branch)
                    {
                        object condition=null;
                        if(!branch.condition.hasValidConnection)unit.defaultValues.TryGetValue(branch.condition.key,out condition);
                        else if(branch.condition.connection.source.unit is Literal booleanLiteral)condition=booleanLiteral.value;
                        if(condition is bool known)node.infeasibleControlOutput=known?branch.ifFalse.key:branch.ifTrue.key;
                    }
                    if(unit is SubgraphUnit nested) {node.subgraphCall=true;node.missingSubgraph=nested.nest.graph==null;}
                    foreach(var relation in unit.relations)
                        if(relation.source is ValueInput dependency)
                        {
                            if(relation.destination is ControlInput controlConsumer)
                                node.valueRequirements.Add(new ValueRequirement {input=dependency.key,destination=controlConsumer.key,destinationIsControl=true});
                            else if(relation.destination is ValueOutput valueConsumer)
                                node.valueRequirements.Add(new ValueRequirement {input=dependency.key,destination=valueConsumer.key});
                        }
                    if(unit is GetVariable getter && TrackedScope(getter) is string readScope)
                    {
                        node.readsVariableUnit=true;node.variableNamePort=getter.name.key;node.variableScope=readScope;node.readsVariable=ConstantName(getter);node.variableFallback=getter.specifyFallback;
                        // Constant variable names are resolved after boundary forwarding.
                    }
                    if(unit is SetVariable setter && TrackedScope(setter) is string writeScope)
                    {
                        node.writesVariableUnit=true;node.variableNamePort=setter.name.key;node.variableScope=writeScope;node.writesVariable=ConstantName(setter);
                        // Constant variable names are resolved after boundary forwarding.
                    }
                    UnitSemanticsReader.Read(unit,node,model);
                    // 0.17: an unmodeled unit is a local barrier for SG008/SG009, not a reason to skip the graph.
                    if(node.unknownEffects)barriers++;
                    model.nodes.Add(node);
                    if(unit is INesterUnit && !(unit is SubgraphUnit))
                        Note(report,path+"/"+unit.guid+": unsupported nester type "+unit.GetType().Name);
                }
                foreach(var edge in graph.controlConnections)
                    model.edges.Add(new Edge {source=edge.source.unit.guid.ToString(),target=edge.destination.unit.guid.ToString(),
                        sourcePort=edge.source.key,targetPort=edge.destination.key,data=false});
                foreach(var edge in graph.valueConnections)
                    model.edges.Add(new Edge {source=edge.source.unit.guid.ToString(),target=edge.destination.unit.guid.ToString(),
                        sourcePort=edge.source.key,targetPort=edge.destination.key,data=true});
                if(graph.invalidConnections.Count>0) {model.variableOrderSupported=false;Note(report,path+": invalid connections omitted: "+graph.invalidConnections.Count);}
                if(!model.variableOrderSupported)
                    report.coverageNotes.Add(path+": SG008/SG009 skipped: dynamic variable name or incomplete graph.");
                else if(barriers>0)
                    model.semanticNotes.Add(barriers+" unit(s) with unmodeled side effects act as local barriers for SG008/SG009 (no proof is made across them).");
                foreach(var semanticNote in model.semanticNotes.Distinct())report.coverageNotes.Add(path+": "+semanticNote);
                report.graphs.Add(model);
                foreach(var sub in graph.units.OfType<SubgraphUnit>().Where(s=>s.nest.graph!=null))
                    Visit(sub.nest.graph,path+"/"+sub.guid,assetPath,ancestors,report,depth+1,path,sub.guid.ToString());
            }
            catch(Exception exception) {Note(report,path+": extraction failed: "+exception.GetType().Name+": "+exception.Message);}
            finally {ancestors.Remove(graph);}
        }
    }
}
