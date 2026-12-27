using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;
namespace ThesisAnalyzer
{
    [Serializable] public sealed class ComparisonSnapshot
    {
        public string schema="graph-comparison-1";
        public string scope="Same open ScriptGraphAsset context; native unit warnings only. Counts are diagnostics, not confirmed defects. Capture again after edits.";
        public NativeDiagnosticSnapshot unity;
        public AnalysisReport plugin;
    }
    public sealed class ComparisonWindow : EditorWindow
    {
        ComparisonSnapshot snapshot;
        GraphModel model;
        Vector2 leftScroll,rightScroll;
        string status="Open the intended Script Graph, then capture both sources.";
        [MenuItem("Tools/Graph Analyzer/Compare with Unity Diagnostics",false,1)]
        public static void Open(){GetWindow<ComparisonWindow>("Analysis comparison").minSize=new Vector2(760,400);}
        void Capture()
        {
            snapshot=null;model=null;
            try
            {
                var context=GraphWindow.active==null?null:GraphWindow.active.context as FlowGraphContext;
                var asset=context==null?null:context.reference.rootObject as ScriptGraphAsset;
                if(asset==null)throw new InvalidOperationException("Open a Script Graph Asset first.");
                var path=DiagnosticLayers.GraphPath(context.reference);
                var report=UnityGraphReader.ReadAndAnalyze(new[]{asset});
                model=report.graphs.FirstOrDefault(g=>g.path==path);
                if(model==null)throw new InvalidOperationException("The current graph could not be extracted.");
                // Force refresh of native analysis; do not reconstruct Unity messages from plugin rules.
                context.analyserProvider.AnalyzeAll();
                var native=new NativeDiagnosticSnapshot {utc=DateTime.UtcNow.ToString("O"),unityVersion=Application.unityVersion,
                    visualScriptingVersion=report.visualScriptingVersion,graphPath=path,assetGuid=AssetDatabase.AssetPathToGUID(model.assetPath)};
                foreach(var unit in context.graph.units)
                    foreach(var warning in unit.Analysis<UnitAnalysis>(context).warnings)
                        native.findings.Add(new Finding{source="Unity Predictive Debugging",rule="UNITY",severity=warning.level.ToString(),
                            graphPath=path,nodeIds=new List<string>{unit.guid.ToString()},message=warning.message});
                // Freeze exactly the current graph on both sides. Root extraction time is not comparable to native time.
                report.scope="Current graph only; timing fields cover root asset extraction and analysis, not a native benchmark.";
                report.graphs=report.graphs.Where(g=>g.path==path).ToList();
                report.findings=FindingView.ForGraph(report.findings,path).ToList();
                snapshot=new ComparisonSnapshot{unity=native,plugin=report};
                DiagnosticLayers.Publish(report);
                status=path+"\nCaptured "+native.utc+". Results are frozen; capture again after edits.";
            }
            catch(Exception ex){snapshot=null;model=null;status="Capture failed: "+ex.Message;}
        }
        void OnGUI()
        {
            EditorGUILayout.LabelField("Same graph · Two independent sources",EditorStyles.boldLabel);
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("Capture both sources"))Capture();
                using(new EditorGUI.DisabledScope(snapshot==null))
                    if(GUILayout.Button("Export comparison JSON"))
                    {
                        var path=EditorUtility.SaveFilePanel("Export comparison","","graph-comparison","json");
                        if(!string.IsNullOrEmpty(path))try{File.WriteAllText(path,JsonUtility.ToJson(snapshot,true));}catch(Exception e){status=e.Message;}
                    }
            }
            EditorGUILayout.LabelField(status,EditorStyles.wordWrappedLabel);
            if(snapshot==null)return;
            var nativeIds=new HashSet<string>(snapshot.unity.findings.SelectMany(f=>f.nodeIds));
            var pluginIds=new HashSet<string>(snapshot.plugin.findings.SelectMany(f=>f.nodeIds));
            EditorGUILayout.HelpBox("Affected nodes — Unity only: "+nativeIds.Except(pluginIds).Count()+" | Both: "+nativeIds.Intersect(pluginIds).Count()+" | Plugin only: "+pluginIds.Except(nativeIds).Count()+"\nSame node does not mean same defect. More messages do not establish better accuracy. Native graph-level warnings and runtime Console errors are outside this capture.",MessageType.Info);
            foreach(var note in snapshot.plugin.coverageNotes)EditorGUILayout.HelpBox(note,MessageType.Info);
            using(new EditorGUILayout.HorizontalScope())
            {
                Column("Unity Predictive Debugging",snapshot.unity.findings,ref leftScroll,false);
                Column("Graph Analyzer",snapshot.plugin.findings,ref rightScroll,true);
            }
        }
        void Column(string title,List<Finding> rows,ref Vector2 scroll,bool plugin)
        {
            using(new EditorGUILayout.VerticalScope(GUILayout.Width((position.width-24)/2)))
            {
                EditorGUILayout.LabelField(title+" · "+rows.Count+" diagnostics",EditorStyles.boldLabel);
                scroll=EditorGUILayout.BeginScrollView(scroll);
                if(rows.Count==0)EditorGUILayout.LabelField("No diagnostics in this capture.",EditorStyles.wordWrappedLabel);
                foreach(var finding in rows)
                    using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField(plugin?FindingText.Title(finding.rule):finding.severity,EditorStyles.wordWrappedLabel);
                        EditorGUILayout.LabelField(plugin?FindingText.Explain(finding):finding.message,EditorStyles.wordWrappedLabel);
                        if(plugin)FindingEvidence.Draw(model,finding);
                        if(GUILayout.Button(plugin?"Locate plugin finding":"Locate Unity diagnostic"))ScriptGraphNavigator.Show(model,finding.nodeIds,plugin);
                    }
                EditorGUILayout.EndScrollView();
            }
        }
    }
}
