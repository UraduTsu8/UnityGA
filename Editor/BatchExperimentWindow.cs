using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;

namespace ThesisAnalyzer
{
    [Serializable] public sealed class BatchTimingSample
    {
        public int repetition;
        public bool unityMeasured=true, pluginMeasured=true;
        public double slowestUnityUnitMs;
        public string slowestUnityUnit="";
        public string order="";
        public double combinedMs;
        public double unityMs, pluginExtractionMs, pluginAnalysisMs, pluginTotalMs;
    }

    [Serializable] public sealed class BatchGraphResult
    {
        public string assetPath="", graphPath="", assetGuid="";
        public bool complete=true;
        public bool budgetExceeded;
        public double elapsedWallMs;
        public string error="", dependencyHash="";
        public List<string> coverageNotes=new List<string>();
        public List<Finding> unityFindings=new List<Finding>();
        public List<Finding> pluginFindings=new List<Finding>();
        public List<BatchTimingSample> timings=new List<BatchTimingSample>();
    }

    [Serializable] public sealed class BatchExperimentReport
    {
        public string schema="thesis-batch-experiment-4";
        public string startedUtc="", finishedUtc="";
        public string unityVersion="", visualScriptingVersion="";
        public string scope="Same extracted root and nested ScriptGraphAsset contexts. Native time sums invalidation and per-unit warning enumeration; progress checkpoints are excluded. Context discovery uses one untimed plugin pass even in Unity only mode. An unchecked source has measured=false; its zero JSON timing is not a measurement. Plugin total includes ReadAndAnalyze. Combined time is their sequential sum only when both sources are measured; otherwise its zero JSON value is not a measurement. It is not a fused analyzer. Setup, warmups, UI and exports excluded. Partial scopes are not comparable. Per-graph wall budget includes setup, warmups, checkpoints and samples. It is cooperative, checked between calls; an individual synchronous call can exceed the budget. Timed-out attempts are discarded, completed samples retained and the graph marked incomplete.";
        public string mode="Both";
        public string protocolVersion="4", operatingSystem="", processor="", analyzerVersion="";
        public double graphBudgetSeconds=30;
        public int warmups;
        public int requestedRepetitions;
        public bool cancelled;
        public List<BatchGraphResult> graphs=new List<BatchGraphResult>();
    }

    public static class BatchExperimentWriter
    {
        public static void Json(BatchExperimentReport report,string path)
        {
            File.WriteAllText(path,JsonUtility.ToJson(report,true),new UTF8Encoding(false));
        }
        public static void Csv(BatchExperimentReport report,string path)
        {
            var b=new StringBuilder("asset_path,graph_path,asset_guid,repetition,order,combined_ms,unity_ms,plugin_extraction_ms,plugin_analysis_ms,plugin_total_ms,unity_diagnostics,plugin_diagnostics,complete,error,dependency_hash,unity_measured,plugin_measured,slowest_unity_unit_ms,slowest_unity_unit,budget_exceeded,graph_elapsed_wall_ms\r\n");
            foreach(var graph in report.graphs)
            {
                if(graph.timings.Count==0)
                    Row(b,graph,null);
                else foreach(var sample in graph.timings) Row(b,graph,sample);
            }
            File.WriteAllText(path,b.ToString(),new UTF8Encoding(true));
        }
        static void Row(StringBuilder b,BatchGraphResult g,BatchTimingSample s)
        {
            string N(double value)=>value.ToString("R",CultureInfo.InvariantCulture);
            b.AppendLine(string.Join(",",Q(g.assetPath),Q(g.graphPath),Q(g.assetGuid),
                s==null?"":s.repetition.ToString(CultureInfo.InvariantCulture),
                Q(s==null?"":s.order),s==null||!s.unityMeasured||!s.pluginMeasured?"":N(s.combinedMs),s==null||!s.unityMeasured?"":N(s.unityMs),s==null||!s.pluginMeasured?"":N(s.pluginExtractionMs),s==null||!s.pluginMeasured?"":N(s.pluginAnalysisMs),s==null||!s.pluginMeasured?"":N(s.pluginTotalMs),
                s==null||!s.unityMeasured?"":g.unityFindings.Count.ToString(CultureInfo.InvariantCulture),s==null||!s.pluginMeasured?"":g.pluginFindings.Count.ToString(CultureInfo.InvariantCulture),
                g.complete?"true":"false",Q(g.error),Q(g.dependencyHash),s==null?"":s.unityMeasured.ToString(),s==null?"":s.pluginMeasured.ToString(),s==null||!s.unityMeasured?"":N(s.slowestUnityUnitMs),Q(s==null?"":s.slowestUnityUnit),g.budgetExceeded?"true":"false",N(g.elapsedWallMs)));
        }
        static string Q(string value)
        {
            value=value??"";
            if(value.Length>0 && "=+-@\t\r\n".IndexOf(value[0])>=0)value="'"+value;
            return "\""+value.Replace("\"","\"\"")+"\"";
        }
    }

    public sealed class BatchExperimentWindow : EditorWindow
    {
        readonly List<ScriptGraphAsset> assets=new List<ScriptGraphAsset>();
        BatchExperimentReport report;
        Vector2 scroll, assetScroll;
        int repetitions=10, warmups=2, warmupIndex, assetIndex, repetitionIndex;
        readonly List<FlowGraphContext> contexts=new List<FlowGraphContext>();
        bool running;
        int modeIndex;
        double graphBudgetSeconds=30;
        readonly Stopwatch graphClock=new Stopwatch();
        double slowestNativeMs;
        string slowestNativeUnit;
        string status="Add Script Graph Assets, then run the experiment.";

        [MenuItem("Tools/Graph Analyzer/Developer/Experiments/Batch Timing",false,122)]
        public static void Open(){GetWindow<BatchExperimentWindow>("Batch experiments").minSize=new Vector2(720,430);}

        void OnEnable(){EditorApplication.update+=Tick;}
        void OnDisable(){if(running)Cancel();EditorApplication.update-=Tick;EditorUtility.ClearProgressBar();}

        void OnGUI()
        {
            EditorGUILayout.LabelField("BATCH PERFORMANCE EXPERIMENT",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Unity and Graph Analyzer results are captured independently. Each timing row is one repetition. Native timing includes reading every unit warning in root and nested graphs. Cancellation is checked between Unity nodes; a running Unity node or plugin pass cannot be interrupted. The per-graph time budget includes all repeats and warmups. Checks occur between synchronous calls, so stopping can exceed the limit. Warmups are discarded. Source order alternates; combined time is the sequential sum. Export is excluded.",MessageType.Info);
            using(new EditorGUI.DisabledScope(running))
            {
                modeIndex=EditorGUILayout.Popup("Analysis mode",modeIndex,new[]{"Both","Plugin only","Unity only"});
                graphBudgetSeconds=Math.Max(1,Math.Min(3600,EditorGUILayout.DoubleField("Time budget per graph (seconds)",graphBudgetSeconds)));
                if(double.IsNaN(graphBudgetSeconds))graphBudgetSeconds=30;
                repetitions=Mathf.Clamp(EditorGUILayout.IntField("Repetitions per graph",repetitions),1,1000);
                warmups=Mathf.Clamp(EditorGUILayout.IntField("Warmups per graph",warmups),0,100);
                using(new EditorGUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("Add selected Script Graph Assets"))AddSelected();
                    if(GUILayout.Button("Clear list"))assets.Clear();
                }
                using(new EditorGUI.DisabledScope(assets.Count==0))
                    if(GUILayout.Button("Run batch experiment"))StartRun();
                EditorGUILayout.LabelField("Queued assets: "+assets.Count);
                assetScroll=EditorGUILayout.BeginScrollView(assetScroll,GUILayout.Height(Mathf.Clamp(position.height*0.2f,60f,140f)));
                for(int i=0;i<assets.Count;i++)
                    using(new EditorGUILayout.HorizontalScope())
                    {
                        assets[i]=(ScriptGraphAsset)EditorGUILayout.ObjectField(assets[i],typeof(ScriptGraphAsset),false);
                        if(GUILayout.Button("Remove",GUILayout.Width(70))){assets.RemoveAt(i);i--;}
                    }
                EditorGUILayout.EndScrollView();
            }
            if(running && GUILayout.Button("Cancel at next checkpoint"))Cancel();
            EditorGUILayout.LabelField(status,EditorStyles.wordWrappedLabel);
            if(report==null)return;
            using(new EditorGUI.DisabledScope(running || report.graphs.Count==0))
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("Export JSON"))ExportJson();
                if(GUILayout.Button("Export CSV"))ExportCsv();
                if(GUILayout.Button("Export JSON + CSV"))ExportBoth();
            }
            scroll=EditorGUILayout.BeginScrollView(scroll);
            foreach(var g in report.graphs)
            {
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(g.assetPath,EditorStyles.boldLabel);
                    EditorGUILayout.LabelField("Unity diagnostics: "+DiagnosticCount(g,true)+" | Graph Analyzer diagnostics: "+DiagnosticCount(g,false)+" | repetitions: "+g.timings.Count);
                    if(g.timings.Count>0)
                    {
                        EditorGUILayout.LabelField("Unity: "+Stats(g.timings.Where(t=>t.unityMeasured).Select(t=>t.unityMs))+" ms");
                        EditorGUILayout.LabelField("Plugin total: "+Stats(g.timings.Where(t=>t.pluginMeasured).Select(t=>t.pluginTotalMs))+" ms");
                        EditorGUILayout.LabelField("Plugin extraction: "+Stats(g.timings.Where(t=>t.pluginMeasured).Select(t=>t.pluginExtractionMs))+" ms | analysis: "+Stats(g.timings.Where(t=>t.pluginMeasured).Select(t=>t.pluginAnalysisMs))+" ms");
                    }
                    if(!string.IsNullOrEmpty(g.error))EditorGUILayout.HelpBox(g.error,MessageType.Error);
                    foreach(var note in g.coverageNotes)EditorGUILayout.LabelField(note,EditorStyles.wordWrappedMiniLabel);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        static string DiagnosticCount(BatchGraphResult graph,bool unity)
        {
            if(!graph.timings.Any(t=>unity?t.unityMeasured:t.pluginMeasured))
                return "No completed measurement";
            return (unity?graph.unityFindings.Count:graph.pluginFindings.Count).ToString(CultureInfo.InvariantCulture);
        }

        static string Stats(IEnumerable<double> source)
        {
            var a=source.OrderBy(x=>x).ToArray();if(a.Length==0)return "N/A";
            var mean=a.Average();var median=a.Length%2==1?a[a.Length/2]:(a[a.Length/2-1]+a[a.Length/2])/2.0;
            var variance=a.Select(x=>(x-mean)*(x-mean)).Average();
            return "mean "+mean.ToString("F3",CultureInfo.InvariantCulture)+", median "+median.ToString("F3",CultureInfo.InvariantCulture)+", SD "+Math.Sqrt(variance).ToString("F3",CultureInfo.InvariantCulture);
        }

        void AddSelected()
        {
            foreach(var obj in Selection.objects)
            {
                var asset=obj as ScriptGraphAsset;
                if(asset!=null && !assets.Contains(asset))assets.Add(asset);
            }
            assets.RemoveAll(a=>a==null);
            status=assets.Count+" Script Graph Asset(s) queued.";
        }

        void StartRun()
        {
            assets.RemoveAll(a=>a==null);if(assets.Count==0)return;
            report=new BatchExperimentReport{graphBudgetSeconds=graphBudgetSeconds,mode=new[]{"Both","Plugin only","Unity only"}[modeIndex],startedUtc=DateTime.UtcNow.ToString("O"),unityVersion=Application.unityVersion,requestedRepetitions=repetitions,warmups=warmups,operatingSystem=SystemInfo.operatingSystem,processor=SystemInfo.processorType,analyzerVersion=new AnalysisReport().analyzerVersion};
            var package=UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(FlowGraph).Assembly);
            report.visualScriptingVersion=package==null?"unknown":package.version;
            assetIndex=0;repetitionIndex=0;running=true;
            status="Experiment started. Do not edit tested graphs or dependencies until it finishes.";
            OpenCurrentAsset();
        }

        void OpenCurrentAsset()
        {
            if(assetIndex>=assets.Count){Finish(false);return;}
            var asset=assets[assetIndex];
            var path=AssetDatabase.GetAssetPath(asset);
            report.graphs.Add(new BatchGraphResult{assetPath=path,graphPath=path,assetGuid=AssetDatabase.AssetPathToGUID(path)});
            repetitionIndex=0;warmupIndex=0;contexts.Clear();graphClock.Restart();
            try
            {
                Checkpoint("Preparing: "+path);
                RequireSavedDependencies(path);
                var setup=UnityGraphReader.ReadAndAnalyze(new[]{asset});
                CheckBudget();
                if(!setup.complete)throw new InvalidOperationException("Incomplete extraction: scope cannot be paired with Unity.");
                foreach(var graph in setup.graphs.Where(g=>modeIndex!=1))
                {
                    var suffix=graph.path.Length==path.Length?"":graph.path.Substring(path.Length+1);
                    var ids=suffix.Length==0?new Guid[0]:suffix.Split('/').Select(Guid.Parse).ToArray();
                    var reference=GraphReference.New(asset,ids,true);
                    var context=reference.Context() as FlowGraphContext;
                    if(context==null)throw new InvalidOperationException("No FlowGraph context for "+graph.path);
                    contexts.Add(context);CheckBudget();
                }
                report.graphs.Last().coverageNotes=setup.coverageNotes;
                report.graphs.Last().dependencyHash=AssetDatabase.GetAssetDependencyHash(path).ToString();
            }
            catch(OperationCanceledException){Cancel();}
            catch(TimeoutException ex){MarkBudgetExceeded(ex.Message);}
            catch(Exception ex){FailCurrent(ex.Message);}
        }

        void Tick()
        {
            if(!running)return;
            if(EditorApplication.isCompiling||EditorApplication.isPlayingOrWillChangePlaymode){Cancel();return;}
            var result=report.graphs.Last();
            if(!string.IsNullOrEmpty(result.error)){NextAsset();return;}
            var progress=(assetIndex+(double)(warmupIndex+repetitionIndex)/Math.Max(1,warmups+repetitions))/Math.Max(1,assets.Count);
            if(EditorUtility.DisplayCancelableProgressBar("Graph Analyzer batch experiment","Graph "+(assetIndex+1)+"/"+assets.Count+", warmups "+warmupIndex+"/"+warmups+", samples "+repetitionIndex+"/"+repetitions,(float)progress)){Cancel();return;}
            RunOneRepetition();
        }

        void Checkpoint(string phase)
        {
            CheckBudget();status=phase;Repaint();
            if(EditorUtility.DisplayCancelableProgressBar("Graph Analyzer batch experiment",phase,(float)assetIndex/Math.Max(1,assets.Count)))
                throw new OperationCanceledException();
        }
        void CheckBudget()
        {
            if(graphClock.Elapsed.TotalSeconds>=report.graphBudgetSeconds)
                throw new TimeoutException("Per-graph wall-time budget of "+report.graphBudgetSeconds.ToString("F1",CultureInfo.InvariantCulture)+" seconds exceeded. The unfinished sample was discarded; completed samples are retained. This is not a successful full run. Last phase: "+status);
        }
        void MarkBudgetExceeded(string message)
        {
            report.graphs.Last().budgetExceeded=true;FailCurrent(message);
        }
        List<Finding> ReadNative(out double milliseconds)
        {
            var rows=new List<Finding>();milliseconds=0;slowestNativeMs=0;slowestNativeUnit="";
            foreach(var context in contexts)
            {
                var path=DiagnosticLayers.GraphPath(context.reference);
                var clock=Stopwatch.StartNew();context.analyserProvider.AnalyzeAll();milliseconds+=clock.Elapsed.TotalMilliseconds;
                int index=0,total=context.graph.units.Count;
                foreach(var unit in context.graph.units)
                {
                    Checkpoint("Unity: "+path+" | node "+(++index)+"/"+total+" | "+unit.GetType().Name+" | "+(warmupIndex<warmups?"warmup "+(warmupIndex+1):"sample "+(repetitionIndex+1)));
                    clock.Restart();
                    foreach(var warning in unit.Analysis<UnitAnalysis>(context).warnings)
                        rows.Add(new Finding{source="Unity Predictive Debugging",rule="UNITY",severity=warning.level.ToString(),graphPath=path,nodeIds=new List<string>{unit.guid.ToString()},message=warning.message});
                    var elapsed=clock.Elapsed.TotalMilliseconds;milliseconds+=elapsed;
                    CheckBudget();
                    if(elapsed>slowestNativeMs){slowestNativeMs=elapsed;slowestNativeUnit=path+" :: "+unit.guid+" :: "+unit.GetType().Name;}
                }
            }
            return rows;
        }

        void RunOneRepetition()
        {
            var result=report.graphs.Last();
            try
            {
                var asset=assets[assetIndex];
                RequireSavedDependencies(result.assetPath);
                if(asset==null||EditorUtility.IsDirty(asset)||AssetDatabase.GetAssetDependencyHash(result.assetPath).ToString()!=result.dependencyHash)
                    throw new InvalidOperationException("Asset or dependencies changed; restart this experiment.");
                bool warming=warmupIndex<warmups;
                bool nativeFirst=(warming?warmupIndex:repetitionIndex)%2==0;
                List<Finding> native=new List<Finding>();AnalysisReport plugin=new AnalysisReport();double nativeMs=0,pluginMs=0;
                Action captureNative=()=>{if(modeIndex!=1)native=ReadNative(out nativeMs);};
                Action capturePlugin=()=>{if(modeIndex==2)return;Checkpoint("Plugin: "+result.assetPath+" | "+(warming?"warmup "+(warmupIndex+1):"sample "+(repetitionIndex+1)));var clock=Stopwatch.StartNew();plugin=UnityGraphReader.ReadAndAnalyze(new[]{asset});pluginMs=clock.Elapsed.TotalMilliseconds;};
                if(nativeFirst){captureNative();CheckBudget();capturePlugin();}else{capturePlugin();CheckBudget();captureNative();}
                CheckBudget();
                RequireSavedDependencies(result.assetPath);
                if(AssetDatabase.GetAssetDependencyHash(result.assetPath).ToString()!=result.dependencyHash)throw new InvalidOperationException("Dependencies changed during sampling.");
                if(!plugin.complete)throw new InvalidOperationException("Incomplete plugin analysis; sample rejected.");
                if(warming){warmupIndex++;Repaint();return;}
                if(repetitionIndex==0)
                {
                    result.unityFindings=native;result.pluginFindings=plugin.findings;if(modeIndex!=2)result.coverageNotes=plugin.coverageNotes;
                }
                else if(Signature(native)!=Signature(result.unityFindings)||Signature(plugin.findings)!=Signature(result.pluginFindings))
                    throw new InvalidOperationException("Diagnostics changed between repetitions; sample rejected and graph marked incomplete.");
                CheckBudget();
                result.timings.Add(new BatchTimingSample{repetition=repetitionIndex+1,order=modeIndex==0?(nativeFirst?"Unity then plugin":"Plugin then Unity"):report.mode,unityMeasured=modeIndex!=1,pluginMeasured=modeIndex!=2,slowestUnityUnitMs=modeIndex==1?0:slowestNativeMs,slowestUnityUnit=modeIndex==1?"":slowestNativeUnit,unityMs=nativeMs,
                    pluginExtractionMs=plugin.extractionMs,pluginAnalysisMs=plugin.analysisMs,pluginTotalMs=pluginMs,combinedMs=modeIndex==0?nativeMs+pluginMs:0});
                repetitionIndex++;
                status="Completed "+result.assetPath+" sample "+repetitionIndex+"/"+repetitions+".";
                Repaint();if(repetitionIndex>=repetitions)NextAsset();
            }
            catch(OperationCanceledException){Cancel();}
            catch(TimeoutException ex){MarkBudgetExceeded(ex.Message);NextAsset();}
            catch(Exception ex){FailCurrent(ex.GetType().Name+": "+ex.Message);NextAsset();}
        }
        static void RequireSavedDependencies(string path)
        {
            foreach(var dependency in AssetDatabase.GetDependencies(path))
                foreach(var obj in AssetDatabase.LoadAllAssetsAtPath(dependency))
                    if(obj!=null&&EditorUtility.IsDirty(obj))throw new InvalidOperationException("Save changed asset or dependency before benchmarking: "+dependency);
        }
        static string Signature(IEnumerable<Finding> findings)
        {
            return string.Join("\n",findings.Select(f=>f.rule+"|"+f.graphPath+"|"+string.Join(";",f.nodeIds.OrderBy(x=>x))+"|"+f.severity+"|"+f.message).OrderBy(x=>x,StringComparer.Ordinal));
        }

        void FailCurrent(string message)
        {
            var result=report.graphs[report.graphs.Count-1];result.complete=false;result.elapsedWallMs=graphClock.Elapsed.TotalMilliseconds;result.error=message;status=result.assetPath+": "+message;
        }
        void NextAsset(){report.graphs.Last().elapsedWallMs=graphClock.Elapsed.TotalMilliseconds;graphClock.Stop();assetIndex++;if(assetIndex>=assets.Count)Finish(false);else OpenCurrentAsset();}
        void Cancel(){if(report!=null){report.cancelled=true;if(running&&report.graphs.Count>0&&repetitionIndex<repetitions)FailCurrent("Cancelled before all requested samples completed.");}Finish(true);}
        void Finish(bool cancelled)
        {
            if(!running)return;running=false;EditorUtility.ClearProgressBar();
            report.finishedUtc=DateTime.UtcNow.ToString("O");
            status=cancelled?"Experiment cancelled. Completed samples are retained and can be exported.":"Batch finished: "+report.graphs.Count(g=>g.complete)+" complete, "+report.graphs.Count(g=>!g.complete)+" incomplete. Export the raw JSON and/or CSV.";Repaint();
        }

        void ExportJson()
        {
            var path=EditorUtility.SaveFilePanel("Export batch experiment JSON","","thesis-batch-experiment","json");if(string.IsNullOrEmpty(path))return;
            try{BatchExperimentWriter.Json(report,path);status="Saved: "+path;}catch(Exception ex){status="Export failed: "+ex.Message;}
        }
        void ExportCsv()
        {
            var path=EditorUtility.SaveFilePanel("Export batch experiment CSV","","thesis-batch-experiment","csv");if(string.IsNullOrEmpty(path))return;
            try{BatchExperimentWriter.Csv(report,path);status="Saved: "+path;}catch(Exception ex){status="Export failed: "+ex.Message;}
        }
        void ExportBoth()
        {
            var path=EditorUtility.SaveFilePanel("Export batch experiment files","","thesis-batch-experiment","json");if(string.IsNullOrEmpty(path))return;
            var stem=Path.Combine(Path.GetDirectoryName(path)??"",Path.GetFileNameWithoutExtension(path));
            try{BatchExperimentWriter.Json(report,stem+".json");BatchExperimentWriter.Csv(report,stem+".csv");status="Saved: "+stem+".json and .csv";}catch(Exception ex){status="Export failed: "+ex.Message;}
        }
    }
}
