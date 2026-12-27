using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;
namespace ThesisAnalyzer
{
    [Serializable] public sealed class NativeDiagnosticSnapshot
    {
        public string schema="unity-baseline-1",source="Unity Predictive Debugging";
        public string utc,unityVersion,visualScriptingVersion,graphPath,assetGuid;
        public string scope="Unit diagnostics in the open Script Graph Asset context; graph-level warnings excluded";
        public List<Finding> findings=new List<Finding>();
    }
    // Reads actual Unity analyser output. Never synthesizes baseline warnings from SG rules.
    public sealed class NativeDiagnosticsWindow : EditorWindow
    {
        readonly List<Finding> rows=new List<Finding>();
        GraphModel model;
        NativeDiagnosticSnapshot capture;
        Vector2 scroll;
        string status="Open a Script Graph and click Read Unity diagnostics.";
        [MenuItem("Tools/Graph Analyzer/Developer/Experiments/Unity Baseline Diagnostics",false,120)]
        public static void Open() {GetWindow<NativeDiagnosticsWindow>("Unity baseline");}
        void OnGUI()
        {
            EditorGUILayout.LabelField("SOURCE: UNITY PREDICTIVE DEBUGGING",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Original Unity diagnostics for the open graph, including Info messages that may not change node colors. Plugin findings are shown separately.",MessageType.Info);
            if(GUILayout.Button("Read Unity diagnostics from open Script Graph")) Read();
            using(new EditorGUI.DisabledScope(capture==null))
                if(GUILayout.Button("Export Unity snapshot JSON")) Export();
            if(GUILayout.Button("Hide plugin display")) DiagnosticLayers.SetVisible(false);
            EditorGUILayout.LabelField(status,EditorStyles.wordWrappedLabel);
            scroll=EditorGUILayout.BeginScrollView(scroll);
            foreach(var f in rows)
            {
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("UNITY · "+f.severity,EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(f.message,EditorStyles.wordWrappedLabel);
                    if(GUILayout.Button("Copy message")) EditorGUIUtility.systemCopyBuffer=f.message;
                    if(GUILayout.Button("Copy graph path and node ID")) EditorGUIUtility.systemCopyBuffer=f.graphPath+"\n"+string.Join(";",f.nodeIds);
                    if(GUILayout.Button("Show Unity node")) ScriptGraphNavigator.Show(model,f.nodeIds,false);
                }
            }
            EditorGUILayout.EndScrollView();
        }
        void Export()
        {
            if(capture==null)return;
            var path=EditorUtility.SaveFilePanel("Export Unity baseline","","unity-baseline","json");
            if(string.IsNullOrEmpty(path))return;
            try {File.WriteAllText(path,JsonUtility.ToJson(capture,true));status="Saved: "+path;}
            catch(Exception ex) {status="Export failed: "+ex.Message;}
        }
        void Read()
        {
            rows.Clear();model=null;capture=null;
            var window=GraphWindow.active;
            var context=window==null?null:window.context as FlowGraphContext;
            if(context==null) {status="Open a Script Graph first.";return;}
            var asset=context.reference.rootObject as ScriptGraphAsset;
            if(asset==null) {status="This viewer supports Script Graph Assets. Open the asset itself.";return;}
            var path=AssetDatabase.GetAssetPath(asset);
            var suffix=string.Join("/",context.reference.parentElementGuids.Select(g=>g.ToString()));
            model=new GraphModel {assetPath=path,path=path+(suffix.Length==0?"":"/"+suffix)};
            try
            {
                context.analyserProvider.AnalyzeAll();
                foreach(var unit in context.graph.units)
                    foreach(var warning in unit.Analysis<UnitAnalysis>(context).warnings)
                        rows.Add(new Finding {source="Unity Predictive Debugging",rule="UNITY",severity=warning.level.ToString(),graphPath=model.path,nodeIds=new List<string>{unit.guid.ToString()},message=warning.message});
                var package=UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(FlowGraph).Assembly);
                capture=new NativeDiagnosticSnapshot {utc=DateTime.UtcNow.ToString("O"),unityVersion=Application.unityVersion,
                    visualScriptingVersion=package==null?"unknown":package.version,graphPath=model.path,
                    assetGuid=AssetDatabase.AssetPathToGUID(path),findings=new List<Finding>(rows)};
                status=model.path+"\nUnity diagnostics: "+rows.Count+". Captured: "+DateTime.Now.ToString("HH:mm:ss")+". Read again after edits.";
            }
            catch(Exception ex) {rows.Clear();status="Could not read Unity diagnostics: "+ex.Message;Debug.LogException(ex);}
        }
    }
}
