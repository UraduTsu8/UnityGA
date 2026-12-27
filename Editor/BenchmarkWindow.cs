using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;

namespace ThesisAnalyzer
{
    // Runs the labeled-corpus experiment: Unity Predictive Debugging (baseline) vs. the plugin
    // vs. baseline + plugin, with automatic scoring against generator labels and timing.
    public sealed class BenchmarkWindow : EditorWindow
    {
        string scalesText="S:1:150, M:2:600, L:4:2000, XL:8:6000";
        int seed=20261014, repetitions=10, warmups=2;
        bool core=true, api=true, running;
        string manifestPath="", status="Generate a corpus or select its manifest.json, then run the experiment.";
        BenchmarkRunReport report;
        readonly Dictionary<string,BenchmarkTruth> truths=new Dictionary<string,BenchmarkTruth>(StringComparer.Ordinal);
        Vector2 scroll;

        [MenuItem("Tools/Graph Analyzer/Developer/Experiments/Labeled Benchmark",false,123)]
        public static void Open(){GetWindow<BenchmarkWindow>("Benchmark corpus").minSize=new Vector2(720,460);}

        void OnGUI()
        {
            EditorGUILayout.LabelField("LABELED BENCHMARK · UNITY BASELINE vs BASELINE + GRAPH ANALYZER",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("1) Generate a corpus of labeled graphs of different scale. Labels are written by the generator, before any analysis. "+
                "2) Run: Unity Predictive Debugging and the plugin analyze every graph; diagnostics are matched to labels automatically. "+
                "3) Export JSON + CSV tables (metrics, per-kind detection, timings). Generated graphs contain deliberate defects; never enter Play Mode with them.",MessageType.Info);
            using(new EditorGUI.DisabledScope(running))
            {
                EditorGUILayout.LabelField("Corpus generation",EditorStyles.boldLabel);
                scalesText=EditorGUILayout.TextField(new GUIContent("Scales","label:multiplicity:targetNodes, comma separated. Multiplicity = copies of every defect and control kind."),scalesText);
                seed=EditorGUILayout.IntField("Seed",seed);
                using(new EditorGUILayout.HorizontalScope()){core=EditorGUILayout.ToggleLeft("core profile",core,GUILayout.Width(120));api=EditorGUILayout.ToggleLeft("api profile",api,GUILayout.Width(120));}
                EditorGUILayout.LabelField("core: "+string.Join(", ",BenchmarkCorpus.KindNames("core",true))+"\napi: "+string.Join(", ",BenchmarkCorpus.KindNames("api",true)),EditorStyles.wordWrappedMiniLabel);
                if(GUILayout.Button("Generate corpus"))Generate();
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Experiment",EditorStyles.boldLabel);
                using(new EditorGUILayout.HorizontalScope())
                {
                    manifestPath=EditorGUILayout.TextField("Manifest",manifestPath);
                    if(GUILayout.Button("Browse",GUILayout.Width(70)))
                    {
                        var path=EditorUtility.OpenFilePanel("Select benchmark manifest",Application.dataPath,"json");
                        if(!string.IsNullOrEmpty(path))manifestPath=ToProjectPath(path);
                    }
                }
                repetitions=Mathf.Clamp(EditorGUILayout.IntField("Repetitions per graph",repetitions),1,200);
                warmups=Mathf.Clamp(EditorGUILayout.IntField("Warmups per graph",warmups),0,50);
                using(new EditorGUI.DisabledScope(string.IsNullOrEmpty(manifestPath)))
                    if(GUILayout.Button("Run benchmark"))Run();
            }
            EditorGUILayout.LabelField(status,EditorStyles.wordWrappedLabel);
            if(report==null)return;
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("Export JSON + CSV tables"))Export();
                if(GUILayout.Button("Save run JSON only"))ExportJsonOnly();
            }
            scroll=EditorGUILayout.BeginScrollView(scroll);
            Summary("All severities",true);
            Summary("Warnings and errors only",false);
            foreach(var g in report.graphs)
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(g.assetPath+"  ·  "+g.totalNodes+" nodes  ·  "+g.defects+" labeled defects",EditorStyles.boldLabel);
                    if(!g.complete){EditorGUILayout.HelpBox(g.error,MessageType.Error);continue;}
                    EditorGUILayout.LabelField("Unity diagnostics: "+g.unityFindings.Count+" | plugin diagnostics: "+g.pluginFindings.Count+" | samples: "+g.timings.Count);
                    if(g.timings.Count>0)EditorGUILayout.LabelField("Mean time — Unity "+g.timings.Average(t=>t.unityMs).ToString("F2",CultureInfo.InvariantCulture)+" ms, plugin "+g.timings.Average(t=>t.pluginTotalMs).ToString("F2",CultureInfo.InvariantCulture)+" ms");
                    EditorGUILayout.LabelField("Defects — both: "+g.outcomes.Count(o=>o.outcome=="Both")+", Unity only: "+g.outcomes.Count(o=>o.outcome=="Unity only")+", plugin only: "+g.outcomes.Count(o=>o.outcome=="Plugin only")+", missed: "+g.outcomes.Count(o=>o.outcome=="Missed by both"));
                }
            EditorGUILayout.EndScrollView();
        }

        void Summary(string title,bool includeInfo)
        {
            var u=new BenchmarkScore();var p=new BenchmarkScore();var c=new BenchmarkScore();
            foreach(var g in report.graphs.Where(g=>g.complete))
            {
                var truth=LoadTruth(g.truthPath);if(truth==null)continue;
                var su=BenchmarkEvaluation.Score(truth,g.unityFindings,false,includeInfo);var sp=BenchmarkEvaluation.Score(truth,g.pluginFindings,true,includeInfo);
                u.Add(su);p.Add(sp);c.Add(BenchmarkEvaluation.Union(truth,su,sp));
            }
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(title,EditorStyles.boldLabel);
                Line("Unity baseline",u);Line("Graph Analyzer",p);Line("Baseline + plugin",c);
            }
        }
        static void Line(string label,BenchmarkScore s)
        {
            string R(double v)=>v<0?"N/A":v.ToString("P1",CultureInfo.InvariantCulture);
            EditorGUILayout.LabelField(label+": TP "+s.tp+", FP "+s.fp+", FN "+s.fn+" | precision "+R(s.Precision)+", recall "+R(s.Recall)+", F1 "+R(s.F1));
        }

        static string ToProjectPath(string absolute)
        {
            var root=Path.GetFullPath(Path.Combine(Application.dataPath,"..")).Replace('\\','/');
            var full=Path.GetFullPath(absolute).Replace('\\','/');
            return full.StartsWith(root+"/",StringComparison.OrdinalIgnoreCase)?full.Substring(root.Length+1):full;
        }

        void Generate()
        {
            try
            {
                var profiles=new List<string>();if(core)profiles.Add("core");if(api)profiles.Add("api");
                if(profiles.Count==0)throw new InvalidOperationException("Select at least one profile.");
                var folder=BenchmarkCorpus.Generate(seed,BenchmarkCorpus.ParseScales(scalesText),profiles);
                manifestPath=folder+"/manifest.json";status="Generated corpus in "+folder+". Labels were written before any analysis.";
            }
            catch(Exception ex){status="Generation failed: "+ex.Message;UnityEngine.Debug.LogException(ex);}
        }

        BenchmarkTruth LoadTruth(string path)
        {
            if(string.IsNullOrEmpty(path))return null;
            if(truths.TryGetValue(path,out var cached))return cached;
            if(!File.Exists(path))return null;
            var truth=JsonUtility.FromJson<BenchmarkTruth>(File.ReadAllText(path));
            if(truth==null || truth.schema!="graph-benchmark-truth-1")return null;
            truths[path]=truth;return truth;
        }

        void Run()
        {
            truths.Clear();
            BenchmarkManifest manifest;
            try
            {
                manifest=JsonUtility.FromJson<BenchmarkManifest>(File.ReadAllText(manifestPath));
                if(manifest==null || manifest.schema!="graph-benchmark-manifest-1" || manifest.truthFiles.Count==0)throw new InvalidDataException("Not a benchmark manifest.");
            }
            catch(Exception ex){status="Cannot read manifest: "+ex.Message;return;}
            if(EditorApplication.isPlayingOrWillChangePlaymode){status="Leave Play Mode before benchmarking.";return;}
            AssetDatabase.SaveAssets();
            var package=UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(FlowGraph).Assembly);
            report=new BenchmarkRunReport{startedUtc=DateTime.UtcNow.ToString("O"),unityVersion=Application.unityVersion,visualScriptingVersion=package==null?"unknown":package.version,
                operatingSystem=SystemInfo.operatingSystem,processor=SystemInfo.processorType,analyzerVersion=new AnalysisReport().analyzerVersion,warmups=warmups,repetitions=repetitions};
            running=true;
            try
            {
                for(int i=0;i<manifest.truthFiles.Count;i++)
                {
                    var result=new BenchmarkGraphResult{truthPath=manifest.truthFiles[i]};report.graphs.Add(result);
                    try{RunGraph(result,i,manifest.truthFiles.Count);}
                    catch(OperationCanceledException){result.complete=false;result.error="Cancelled.";report.cancelled=true;break;}
                    catch(Exception ex){result.complete=false;result.error=ex.GetType().Name+": "+ex.Message;}
                }
            }
            finally{running=false;EditorUtility.ClearProgressBar();report.finishedUtc=DateTime.UtcNow.ToString("O");}
            status=(report.cancelled?"Cancelled. ":"Finished. ")+report.graphs.Count(g=>g.complete)+" complete, "+report.graphs.Count(g=>!g.complete)+" incomplete graph(s). Export the tables.";
            Repaint();
        }

        void Progress(string text,float value)
        {
            if(EditorUtility.DisplayCancelableProgressBar("Graph Analyzer benchmark",text,value))throw new OperationCanceledException();
        }

        void RunGraph(BenchmarkGraphResult result,int index,int count)
        {
            var truth=LoadTruth(result.truthPath);
            if(truth==null)throw new InvalidDataException("Missing or invalid truth file "+result.truthPath);
            result.assetPath=truth.assetPath;result.profile=truth.profile;result.scaleLabel=truth.scaleLabel;result.multiplicity=truth.multiplicity;
            result.rootNodes=truth.rootNodeCount;result.totalNodes=truth.totalNodeCount;result.defects=truth.defects.Count;result.controls=truth.controls.Count;
            var asset=AssetDatabase.LoadAssetAtPath<ScriptGraphAsset>(truth.assetPath);
            if(asset==null)throw new FileNotFoundException("Benchmark asset not found: "+truth.assetPath);
            Progress("Preparing "+truth.assetPath,(float)index/count);
            var setup=UnityGraphReader.ReadAndAnalyze(new[]{asset});
            if(!setup.complete)throw new InvalidOperationException("Incomplete extraction; graph cannot be scored.");
            var error=BenchmarkEvaluation.ValidateTruth(truth,setup);if(error!=null)throw new InvalidDataException(error);
            result.coverageNotes=setup.coverageNotes;
            var contexts=new List<FlowGraphContext>();
            foreach(var graph in setup.graphs)
            {
                var suffix=graph.path.Length==truth.assetPath.Length?"":graph.path.Substring(truth.assetPath.Length+1);
                var ids=suffix.Length==0?new Guid[0]:suffix.Split('/').Select(Guid.Parse).ToArray();
                var context=GraphReference.New(asset,ids,true).Context() as FlowGraphContext;
                if(context==null)throw new InvalidOperationException("No FlowGraph context for "+graph.path);
                contexts.Add(context);
            }
            string unitySignature=null,pluginSignature=null;
            for(int k=0;k<warmups+repetitions;k++)
            {
                bool warming=k<warmups;int sample=warming?k:k-warmups;
                Progress(truth.assetPath+(warming?" · warmup "+(k+1):" · sample "+(sample+1)+"/"+repetitions),(index+(float)(k+1)/(warmups+repetitions))/count);
                bool unityFirst=sample%2==0;
                List<Finding> native=null;double nativeMs=0,pluginMs=0;AnalysisReport plugin=null;
                Action runUnity=()=>native=ReadNative(contexts,out nativeMs);
                Action runPlugin=()=>{var clock=Stopwatch.StartNew();plugin=UnityGraphReader.ReadAndAnalyze(new[]{asset});pluginMs=clock.Elapsed.TotalMilliseconds;};
                if(unityFirst){runUnity();runPlugin();}else{runPlugin();runUnity();}
                if(!plugin.complete)throw new InvalidOperationException("Incomplete plugin analysis during sampling.");
                if(warming)continue;
                var us=Signature(native);var ps=Signature(plugin.findings);
                if(unitySignature==null){unitySignature=us;pluginSignature=ps;result.unityFindings=native;result.pluginFindings=plugin.findings;}
                else if(us!=unitySignature || ps!=pluginSignature)throw new InvalidOperationException("Diagnostics changed between repetitions; graph rejected.");
                result.timings.Add(new BenchmarkTimingSample{repetition=sample+1,order=unityFirst?"Unity then plugin":"Plugin then Unity",unityMs=nativeMs,
                    pluginExtractionMs=plugin.extractionMs,pluginAnalysisMs=plugin.analysisMs,pluginTotalMs=pluginMs,combinedMs=nativeMs+pluginMs});
            }
            result.outcomes=BenchmarkEvaluation.Outcomes(truth,result.unityFindings,result.pluginFindings);
        }

        static List<Finding> ReadNative(List<FlowGraphContext> contexts,out double milliseconds)
        {
            var rows=new List<Finding>();milliseconds=0;
            foreach(var context in contexts)
            {
                var path=DiagnosticLayers.GraphPath(context.reference);
                var clock=Stopwatch.StartNew();
                context.analyserProvider.AnalyzeAll();
                foreach(var unit in context.graph.units)
                    foreach(var warning in unit.Analysis<UnitAnalysis>(context).warnings)
                        rows.Add(new Finding{source=BenchmarkEvaluation.Unity,rule="UNITY",severity=warning.level.ToString(),graphPath=path,nodeIds=new List<string>{unit.guid.ToString()},message=warning.message});
                milliseconds+=clock.Elapsed.TotalMilliseconds;
            }
            return rows;
        }

        static string Signature(IEnumerable<Finding> findings)
        {
            return string.Join("\n",findings.Select(f=>f.rule+"|"+f.graphPath+"|"+string.Join(";",f.nodeIds.OrderBy(x=>x,StringComparer.Ordinal))+"|"+f.severity+"|"+f.message).OrderBy(x=>x,StringComparer.Ordinal));
        }

        void Export()
        {
            var folder=EditorUtility.SaveFolderPanel("Export benchmark results","","");
            if(string.IsNullOrEmpty(folder))return;
            try
            {
                var stem="graph-benchmark";
                File.WriteAllText(Path.Combine(folder,stem+"-run.json"),JsonUtility.ToJson(report,true));
                BenchmarkEvaluation.ExportCsv(report,LoadTruth,folder,stem);
                status="Saved "+stem+"-run.json, -metrics-all.csv, -metrics-warnings.csv, -kinds.csv and -timings.csv in "+folder;
            }
            catch(Exception ex){status="Export failed: "+ex.Message;UnityEngine.Debug.LogException(ex);}
        }
        void ExportJsonOnly()
        {
            var path=EditorUtility.SaveFilePanel("Save benchmark run","","graph-benchmark-run","json");if(string.IsNullOrEmpty(path))return;
            try{File.WriteAllText(path,JsonUtility.ToJson(report,true));status="Saved "+path;}catch(Exception ex){status="Export failed: "+ex.Message;}
        }
    }
}
