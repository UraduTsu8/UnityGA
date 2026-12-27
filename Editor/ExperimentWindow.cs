using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Text;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ThesisAnalyzer
{
    [Serializable] public sealed class LabeledProblem
    {
        public string id="", graphPath="", nodeIds="", description="";
    }
    public enum ReviewResult {Pending, TrueProblem, FalseAlarm}
    [Serializable] public sealed class ObservedDiagnostic
    {
        public string source="", rule="", graphPath="", nodeIds="", message="";
        public ReviewResult review;
        // TrueProblem: independent ground-truth ID; FalseAlarm: canonical false-alarm ID.
        public string matchId="";
    }
    [Serializable] public sealed class ExperimentData
    {
        public string schema="thesis-experiment-1", savedUtc="", notes="";
        public string baselineProvenance="Manual transcription of actual Unity Predictive Debugging observations";
        public string baselineEvidence="";
        public bool baselineInspectionComplete, truthComplete;
        public AnalysisReport snapshot;
        public NativeDiagnosticSnapshot importedBaseline;
        public List<LabeledProblem> truth=new List<LabeledProblem>();
        public List<ObservedDiagnostic> observations=new List<ObservedDiagnostic>();
    }
    public static class ExperimentImport
    {
        public static string SnapshotError(AnalysisReport report)
        {
            if(report==null || report.graphs==null || report.findings==null) return "Missing graph snapshot.";
            var paths=new HashSet<string>(StringComparer.Ordinal);
            foreach(var graph in report.graphs)
            {
                if(graph==null || string.IsNullOrWhiteSpace(graph.path) || !paths.Add(graph.path) || graph.nodes==null)
                    return "Invalid or duplicate graph path.";
                var ids=new HashSet<string>(StringComparer.Ordinal);
                if(graph.nodes.Any(n=>n==null || string.IsNullOrWhiteSpace(n.id) || !ids.Add(n.id)))
                    return "Invalid or duplicate node ID.";
            }
            foreach(var finding in report.findings)
                if(!ValidFinding(report,finding))return "A diagnostic refers to a missing graph/node or has no message.";
            return null;
        }
        public static bool ValidFinding(AnalysisReport report,Finding finding)
        {
            if(finding==null || finding.nodeIds==null || finding.nodeIds.Count==0 || string.IsNullOrWhiteSpace(finding.message))return false;
            var graph=report.graphs.FirstOrDefault(g=>g.path==finding.graphPath);
            return graph!=null && finding.nodeIds.All(id=>graph.nodes.Any(n=>n.id==id));
        }
        public static ObservedDiagnostic Observation(Finding finding,string source)
        {
            return new ObservedDiagnostic{source=source,rule=finding.rule,graphPath=finding.graphPath,
                nodeIds=string.Join(";",finding.nodeIds),message=finding.message,review=ReviewResult.Pending,matchId=""};
        }
        public static ExperimentData FromComparison(ComparisonSnapshot capture,string origin)
        {
            if(capture==null || capture.schema!="graph-comparison-1" || capture.unity==null ||
                capture.unity.schema!="unity-baseline-1" || capture.unity.source!="Unity Predictive Debugging" || capture.unity.findings==null)
                throw new InvalidDataException("Expected graph-comparison-1 JSON exported by Compare current graph, not a batch report or experiment file.");
            var error=SnapshotError(capture.plugin);if(error!=null)throw new InvalidDataException(error);
            if(capture.plugin.graphs.Count!=1 || capture.plugin.graphs[0].path!=capture.unity.graphPath)
                throw new InvalidDataException("Unity and plugin must cover the same single graph context.");
            if(capture.unity.unityVersion!=capture.plugin.unityVersion || capture.unity.visualScriptingVersion!=capture.plugin.visualScriptingVersion)
                throw new InvalidDataException("Unity or Visual Scripting versions do not match between sources.");
            if(capture.plugin.findings.Any(f=>f.source!="Thesis plugin") ||
                capture.unity.findings.Any(f=>!ValidFinding(capture.plugin,f) || f.source!="Unity Predictive Debugging" || f.graphPath!=capture.unity.graphPath))
                throw new InvalidDataException("Invalid diagnostic source or graph/node location in comparison.");
            // Freeze a detached copy: human reviews never change captured source messages.
            var copy=JsonUtility.FromJson<ComparisonSnapshot>(JsonUtility.ToJson(capture));
            var data=new ExperimentData{snapshot=copy.plugin,importedBaseline=copy.unity,
                baselineProvenance="Imported original Unity unit diagnostics from graph-comparison-1",
                baselineEvidence=origin+" | Captured UTC: "+copy.unity.utc+" | "+copy.unity.scope,
                notes="Imported after predictions were available. Ground truth has NOT been inferred from findings. Record independent labeling evidence and review scope before confirming completeness."};
            data.observations.AddRange(copy.unity.findings.Select(f=>Observation(f,"Unity Predictive Debugging")));
            data.observations.AddRange(copy.plugin.findings.Select(f=>Observation(f,"Thesis plugin")));
            return data;
        }
        public static string NextId(ExperimentData data,string prefix)
        {
            var used=new HashSet<string>(data.truth.Select(t=>t.id).Concat(data.observations.Select(o=>o.matchId)),StringComparer.Ordinal);
            int i=1;while(used.Contains(prefix+i.ToString("D3",CultureInfo.InvariantCulture)))i++;
            return prefix+i.ToString("D3",CultureInfo.InvariantCulture);
        }
    }
    public sealed class ExperimentCounts
    {
        public int tp, fp, fn, raw;
        public double Precision => tp+fp==0 ? -1 : (double)tp/(tp+fp);
        public double Recall => tp+fn==0 ? -1 : (double)tp/(tp+fn);
        public double FalseDiscovery => tp+fp==0 ? -1 : (double)fp/(tp+fp);
    }
    public static class ExperimentEvaluation
    {
        public static string Validate(ExperimentData data)
        {
            if(data==null || data.schema!="thesis-experiment-1" || data.snapshot==null) return "Load a valid snapshot first.";
            if(data.truth==null || data.observations==null || data.snapshot.graphs==null || data.snapshot.findings==null) return "Invalid experiment lists.";
            if(data.truth.Any(t=>t==null) || data.observations.Any(o=>o==null) ||
                data.snapshot.graphs.Any(g=>g==null || g.nodes==null || g.nodes.Any(n=>n==null)) ||
                data.snapshot.findings.Any(f=>f==null || f.nodeIds==null)) return "Invalid null entry in experiment snapshot.";
            var snapshotError=ExperimentImport.SnapshotError(data.snapshot);if(snapshotError!=null)return snapshotError;
            if(data.importedBaseline!=null)
            {
                var baseline=data.importedBaseline;
                if(baseline.schema!="unity-baseline-1" || baseline.source!="Unity Predictive Debugging" || baseline.findings==null ||
                    data.snapshot.graphs.Count!=1 || data.snapshot.graphs[0].path!=baseline.graphPath ||
                    baseline.unityVersion!=data.snapshot.unityVersion || baseline.visualScriptingVersion!=data.snapshot.visualScriptingVersion ||
                    baseline.findings.Any(f=>!ExperimentImport.ValidFinding(data.snapshot,f) || f.source!="Unity Predictive Debugging"))
                    return "Invalid imported Unity baseline.";
                var captured=baseline.findings.Select(f=>DiagnosticKey(f.rule,f.graphPath,string.Join(";",f.nodeIds),f.message)).OrderBy(x=>x,StringComparer.Ordinal);
                var observed=data.observations.Where(o=>o.source=="Unity Predictive Debugging").Select(o=>DiagnosticKey(o.rule,o.graphPath,o.nodeIds,o.message)).OrderBy(x=>x,StringComparer.Ordinal);
                if(!captured.SequenceEqual(observed))return "Unity observations do not match the imported baseline. Import the original comparison again.";
            }
            if(!data.snapshot.complete) return "Partial graph extraction: resolve coverage errors first.";
            if(!data.truthComplete || !data.baselineInspectionComplete) return "Confirm complete ground truth and baseline inspection before calculating.";
            if(string.IsNullOrWhiteSpace(data.baselineEvidence)) return "Record baseline evidence (e.g. screenshot filename and observation conditions).";
            var ids=new HashSet<string>();
            foreach(var issue in data.truth)
            {
                if(string.IsNullOrWhiteSpace(issue.id) || issue.id!=issue.id.Trim() || !ids.Add(issue.id)) return "Ground-truth IDs must be nonempty and unique.";
                if(string.IsNullOrWhiteSpace(issue.description) || !LocationValid(data,issue.graphPath,issue.nodeIds)) return "Ground truth must describe a problem and reference existing graph/node IDs.";
            }
            foreach(var item in data.observations)
            {
                if(item.source!="Unity Predictive Debugging" && item.source!="Thesis plugin") return "Unknown diagnostic source.";
                if(string.IsNullOrWhiteSpace(item.message) || !LocationValid(data,item.graphPath,item.nodeIds)) return "Diagnostic message/location is missing or invalid.";
                if(!Enum.IsDefined(typeof(ReviewResult),item.review) || item.review==ReviewResult.Pending || string.IsNullOrWhiteSpace(item.matchId)) return "Review every diagnostic and assign a problem/false-alarm ID.";
                if(item.review==ReviewResult.TrueProblem)
                {
                    var issue=data.truth.FirstOrDefault(t=>t.id==item.matchId);
                    if(issue==null || issue.graphPath!=item.graphPath) return "True detections must match ground truth in the same graph.";
                    if(!Split(issue.nodeIds).Intersect(Split(item.nodeIds),StringComparer.Ordinal).Any())
                        return "A true detection must overlap the labeled problem's node IDs. Verify the location; do not relabel an unrelated node.";
                }
            }
            if(data.observations.Any(o=>o.review==ReviewResult.FalseAlarm && ids.Contains(o.matchId)))
                return "False-alarm IDs must be separate from ground-truth problem IDs.";
            var expected=data.snapshot.findings.Select(f=>f.rule+"|"+f.graphPath+"|"+CanonicalNodes(string.Join(";",f.nodeIds))+"|"+f.message).OrderBy(x=>x,StringComparer.Ordinal);
            var actual=data.observations.Where(o=>o.source=="Thesis plugin").Select(o=>o.rule+"|"+o.graphPath+"|"+CanonicalNodes(o.nodeIds)+"|"+o.message).OrderBy(x=>x,StringComparer.Ordinal);
            if(!expected.SequenceEqual(actual)) return "Plugin observations do not match the frozen report. Recreate this experiment from the original analysis.";
            // A false-alarm group must refer to the same graph and affected node set.
            foreach(var group in data.observations.Where(o=>o.review==ReviewResult.FalseAlarm).GroupBy(o=>o.matchId))
                if(group.Select(o=>o.graphPath+"|"+CanonicalNodes(o.nodeIds)).Distinct().Count()>1)
                    return "A shared false-alarm ID must refer to the same graph/node set.";
            return null;
        }
        public static string Outcome(ExperimentData data,string problemId)
        {
            bool unity=data.observations.Any(o=>o.review==ReviewResult.TrueProblem && o.matchId==problemId && o.source=="Unity Predictive Debugging");
            bool plugin=data.observations.Any(o=>o.review==ReviewResult.TrueProblem && o.matchId==problemId && o.source=="Thesis plugin");
            return unity?(plugin?"Both":"Unity only"):(plugin?"Plugin only":"Missed by both");
        }
        public static void ExportCsv(ExperimentData data,string path)
        {
            var error=Validate(data);if(error!=null)throw new InvalidOperationException(error);
            var b=new StringBuilder("record_type,source,id,graph_path,node_ids,description,outcome,raw,tp,fp,fn,precision,recall,false_discovery_share\r\n");
            foreach(var source in new[]{"Unity Predictive Debugging","Thesis plugin",null})
            {
                var c=Count(data,source);
                CsvRow(b,"metrics",source??"Unity + plugin","","","","","",c.raw.ToString(),c.tp.ToString(),c.fp.ToString(),c.fn.ToString(),Metric(c.Precision),Metric(c.Recall),Metric(c.FalseDiscovery));
            }
            foreach(var issue in data.truth)
                CsvRow(b,"problem","",issue.id,issue.graphPath,issue.nodeIds,issue.description,Outcome(data,issue.id),"","","","","","","");
            foreach(var group in data.observations.Where(o=>o.review==ReviewResult.FalseAlarm).GroupBy(o=>o.matchId))
                CsvRow(b,"false_alarm",string.Join(" + ",group.Select(o=>o.source).Distinct().OrderBy(x=>x)),group.Key,group.First().graphPath,CanonicalNodes(group.First().nodeIds),string.Join(" | ",group.Select(o=>o.message).Distinct()),"Human-reviewed false alarm","","","","","","","");
            File.WriteAllText(path,b.ToString(),new UTF8Encoding(true));
        }
        static string Metric(double value){return value<0?"N/A":value.ToString("R",CultureInfo.InvariantCulture);}
        static void CsvRow(StringBuilder b,params string[] cells)
        {
            b.AppendLine(string.Join(",",cells.Select(cell=>
            {
                var value=cell??"";
                if(value.Length>0 && "=+-@\t\r\n".IndexOf(value[0])>=0)value="'"+value;
                return "\""+value.Replace("\"","\"\"")+"\"";
            })));
        }
        static string DiagnosticKey(string rule,string path,string nodes,string message)
        {return rule+"|"+path+"|"+CanonicalNodes(nodes)+"|"+message;}
        public static string CanonicalNodes(string value) {return string.Join(";",Split(value).OrderBy(s=>s,StringComparer.Ordinal));}
        public static string[] Split(string value) {return (value??"").Split(new[]{';',',',' ','\n','\r'},StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();}
        static bool LocationValid(ExperimentData data,string path,string ids)
        {
            var graph=data.snapshot.graphs.FirstOrDefault(g=>g.path==path);
            var nodes=Split(ids);
            return graph!=null && nodes.Length>0 && nodes.All(id=>graph.nodes.Any(n=>n.id==id));
        }
        public static ExperimentCounts Count(ExperimentData data,string source)
        {
            var error=Validate(data); if(error!=null) throw new InvalidOperationException(error);
            var rows=data.observations.Where(o=>source==null || o.source==source).ToArray();
            int tp=rows.Where(o=>o.review==ReviewResult.TrueProblem).Select(o=>o.matchId).Distinct().Count();
            return new ExperimentCounts {tp=tp,fn=data.truth.Count-tp,
                fp=rows.Where(o=>o.review==ReviewResult.FalseAlarm).Select(o=>o.matchId).Distinct().Count(),raw=rows.Length};
        }
    }
    public static class ExperimentSelfTests
    {
        [MenuItem("Tools/Graph Analyzer/Developer/Tests/Run Comparison Tests",false,152)]
        public static void Run()
        {
            int passed=0;
            Action<bool,string> check=(ok,label)=>{if(!ok) throw new Exception("FAILED: "+label);passed++;};
            var d=new ExperimentData {snapshot=new AnalysisReport(),truthComplete=true,baselineInspectionComplete=true,baselineEvidence="Synthetic test fixture, not experiment evidence"};
            var g=new GraphModel{path="g"};g.nodes.Add(new Node{id="n"});d.snapshot.graphs.Add(g);
            d.truth.Add(new LabeledProblem{id="T1",graphPath="g",nodeIds="n",description="Known problem"});
            d.truth.Add(new LabeledProblem{id="T2",graphPath="g",nodeIds="n",description="Different known problem"});
            d.observations.Add(new ObservedDiagnostic{source="Unity Predictive Debugging",graphPath="g",nodeIds="n",message="baseline",review=ReviewResult.TrueProblem,matchId="T1"});
            d.snapshot.findings.Add(new Finding{rule="SG001",graphPath="g",nodeIds=new List<string>{"n"},message="plugin"});
            var plugin=new ObservedDiagnostic{source="Thesis plugin",rule="SG001",graphPath="g",nodeIds="n",message="plugin",review=ReviewResult.TrueProblem,matchId="T1"};d.observations.Add(plugin);
            check(ExperimentEvaluation.Count(d,null).tp==1,"overlapping true problem counted once");
            check(ExperimentEvaluation.Count(d,null).fn==1,"missed truth retained");
            plugin.matchId="T2";
            check(ExperimentEvaluation.Count(d,null).tp==2,"distinct detections combined");
            check(ExperimentEvaluation.Count(d,"Unity Predictive Debugging").tp==1,"baseline remains separate");
            plugin.review=ReviewResult.Pending;check(ExperimentEvaluation.Validate(d)!=null,"pending review blocks metrics");
            plugin.review=ReviewResult.TrueProblem;plugin.matchId="unknown";check(ExperimentEvaluation.Validate(d)!=null,"unknown truth rejected");plugin.matchId="T2";
            d.baselineInspectionComplete=false;check(ExperimentEvaluation.Validate(d)!=null,"incomplete baseline rejected");d.baselineInspectionComplete=true;
            d.snapshot.complete=false;check(ExperimentEvaluation.Validate(d)!=null,"partial extraction rejected");d.snapshot.complete=true;
            plugin.message="modified";check(ExperimentEvaluation.Validate(d)!=null,"plugin provenance tampering rejected");plugin.message="plugin";
            var baseline=d.observations[0];baseline.review=ReviewResult.FalseAlarm;baseline.matchId="F1";plugin.review=ReviewResult.FalseAlarm;plugin.matchId="F1";
            check(ExperimentEvaluation.Count(d,null).fp==1,"duplicate false alarm counted once");
            var empty=new ExperimentData{snapshot=new AnalysisReport(),truthComplete=true,baselineInspectionComplete=true,baselineEvidence="Empty fixture"};
            var counts=ExperimentEvaluation.Count(empty,null);
            check(counts.Precision<0 && counts.Recall<0,"zero denominators are N/A");
            g.nodes.Add(new Node{id="other"});
            baseline.review=ReviewResult.TrueProblem;baseline.matchId="T1";baseline.nodeIds="other";
            check(ExperimentEvaluation.Validate(d)!=null,"same graph but unrelated node rejected");baseline.nodeIds="n";
            plugin.matchId="T1";check(ExperimentEvaluation.Validate(d)!=null,"false alarm ID cannot collide with truth");plugin.matchId="F1";
            check(ExperimentEvaluation.Outcome(d,"T1")=="Unity only","baseline-only problem classified");
            check(ExperimentEvaluation.Outcome(d,"T2")=="Missed by both","missed problem classified");
            plugin.review=ReviewResult.TrueProblem;plugin.matchId="T2";
            check(ExperimentEvaluation.Outcome(d,"T2")=="Plugin only","additional plugin detection classified");
            plugin.matchId="T1";check(ExperimentEvaluation.Outcome(d,"T1")=="Both","overlap classified");
            d.truth.Add(null);check(ExperimentEvaluation.Validate(d)!=null,"malformed truth rejected");d.truth.RemoveAt(d.truth.Count-1);
            check(ExperimentEvaluation.Validate(d)==null,"valid experiment remains accepted");
            var capture=new ComparisonSnapshot{plugin=d.snapshot,unity=new NativeDiagnosticSnapshot{graphPath="g"}};
            var imported=ExperimentImport.FromComparison(capture,"fixture.json");
            check(imported.truth.Count==0 && !imported.truthComplete && !imported.baselineInspectionComplete,"import does not invent truth or completeness");
            check(imported.observations.Count==1 && imported.observations.All(o=>o.review==ReviewResult.Pending && o.matchId==""),"imported predictions remain pending");
            check(!ReferenceEquals(imported.snapshot,capture.plugin),"import detaches source snapshot");
            check(imported.importedBaseline!=null && imported.importedBaseline.findings.Count==0,"zero native diagnostics retained as explicit baseline");
            imported.truth.Add(new LabeledProblem{id="P001",graphPath="g",nodeIds="n",description="Fixture problem"});
            imported.truthComplete=true;imported.baselineInspectionComplete=true;
            imported.observations[0].review=ReviewResult.TrueProblem;imported.observations[0].matchId="P001";
            check(ExperimentEvaluation.Validate(imported)==null,"reviewed zero-baseline import validates");
            check(ExperimentImport.NextId(imported,"P")=="P002","new problem IDs avoid collisions");
            imported.observations.Add(new ObservedDiagnostic{source="Unity Predictive Debugging",graphPath="g",nodeIds="n",message="invented",review=ReviewResult.TrueProblem,matchId="P001"});
            check(ExperimentEvaluation.Validate(imported)!=null,"adding native observation to frozen zero baseline rejected");
            capture.unity.findings.Add(new Finding{source="Unity Predictive Debugging",rule="UNITY",graphPath="g",nodeIds=new List<string>{"n"},message="native"});
            var nonempty=ExperimentImport.FromComparison(capture,"fixture.json");
            check(nonempty.observations.Count==2 && nonempty.observations[0].message=="native","native observations imported verbatim");
            Action<ComparisonSnapshot,string> rejects=(c,label)=>{bool failed=false;try{ExperimentImport.FromComparison(c,"fixture");}catch(InvalidDataException){failed=true;}check(failed,label);};
            capture.unity.graphPath="wrong";rejects(capture,"mismatched capture scope rejected");capture.unity.graphPath="g";
            capture.unity.unityVersion="wrong";rejects(capture,"mismatched capture versions rejected");capture.unity.unityVersion=null;
            capture.unity.findings[0].nodeIds[0]="missing";rejects(capture,"missing native node rejected");capture.unity.findings[0].nodeIds[0]="n";
            capture.unity.findings[0].source="Thesis plugin";rejects(capture,"plugin cannot masquerade as baseline");capture.unity.findings[0].source="Unity Predictive Debugging";
            capture.schema="thesis-batch-experiment-4";rejects(capture,"batch report is not a graph comparison");
            Debug.Log("Comparison tests: "+passed+" passed.");
            EditorUtility.DisplayDialog("Comparison tests",passed+" passed. These synthetic tests are not thesis experiment results.","OK");
        }
    }
    public sealed class ExperimentWindow : EditorWindow
    {
        ExperimentData data=new ExperimentData();
        Vector2 scroll;
        string status="";
        [MenuItem("Tools/Graph Analyzer/Developer/Experiments/Manual Labeling (Experiment Comparison)",false,121)]
        public static void Open() {GetWindow<ExperimentWindow>("Experiment comparison");}
        void OnEnable() {minSize=new Vector2(700,450);}
        void OnGUI()
        {
            EditorGUILayout.LabelField("UNITY BASELINE / GRAPH ANALYZER",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Import original Unity and plugin observations from a comparison JSON, or record Unity manually. Import does not label problems or confirm correctness. Define ground truth independently before inspecting predictions for formal evaluation.",MessageType.Info);
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("New from latest analysis")) ImportLatest();
                if(GUILayout.Button("Import comparison JSON")) ImportComparison();
            }
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("Load experiment JSON")) Load();
                if(GUILayout.Button("Save experiment JSON")) Save();
            }
            if(!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status,MessageType.Info);
            if(data.snapshot==null) return;
            scroll=EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("Snapshot: "+data.snapshot.utc+" / Unity "+data.snapshot.unityVersion);
            if(data.importedBaseline!=null)
                EditorGUILayout.HelpBox("Imported Unity baseline: "+data.importedBaseline.findings.Count+" unit diagnostics. Captured source messages are read-only. Review both completeness checkboxes manually; no graph-level/runtime diagnostics are implied.",MessageType.Info);
            EditorGUILayout.LabelField("Notes / experiment conditions");data.notes=EditorGUILayout.TextArea(data.notes,GUILayout.Height(45));
            EditorGUILayout.LabelField("Baseline evidence (screenshots, settings, context)");
            data.baselineEvidence=EditorGUILayout.TextArea(data.baselineEvidence,GUILayout.Height(45));
            data.truthComplete=EditorGUILayout.ToggleLeft("Ground truth is complete for this frozen graph snapshot",data.truthComplete);
            data.baselineInspectionComplete=EditorGUILayout.ToggleLeft("All actual Unity baseline diagnostics in the same scope have been recorded (including zero)",data.baselineInspectionComplete);
            EditorGUILayout.Space();EditorGUILayout.LabelField("1. Independent ground truth",EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            if(GUILayout.Button("Add labeled problem")) {data.truth.Add(new LabeledProblem {id=ExperimentImport.NextId(data,"P"),graphPath=data.snapshot.graphs.FirstOrDefault()?.path??""});data.truthComplete=false;}
            for(int i=0;i<data.truth.Count;i++)
            {
                var issue=data.truth[i];
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    issue.id=EditorGUILayout.TextField("Problem ID",issue.id);
                    DrawLocation(ref issue.graphPath,ref issue.nodeIds);
                    EditorGUILayout.LabelField("Problem description (your assessment)");
                    issue.description=EditorGUILayout.TextArea(issue.description,GUILayout.MinHeight(40));
                    if(GUILayout.Button("Remove problem")) {data.truth.RemoveAt(i);i--;data.truthComplete=false;}
                }
            }
            if(EditorGUI.EndChangeCheck())data.truthComplete=false;
            EditorGUILayout.Space();EditorGUILayout.LabelField("2. Observed diagnostics and review",EditorStyles.boldLabel);
            if(data.importedBaseline==null && GUILayout.Button("Add actual Unity baseline diagnostic"))
            {data.observations.Add(new ObservedDiagnostic {source="Unity Predictive Debugging",graphPath=data.snapshot.graphs.FirstOrDefault()?.path??""});data.baselineInspectionComplete=false;}
            for(int i=0;i<data.observations.Count;i++)
            {
                var row=data.observations[i];
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("SOURCE: "+(row.source=="Thesis plugin"?"Graph Analyzer":row.source),EditorStyles.boldLabel);
                    bool plugin=row.source=="Thesis plugin";
                    bool frozen=plugin || data.importedBaseline!=null;
                    EditorGUI.BeginChangeCheck();
                    using(new EditorGUI.DisabledScope(frozen))
                    {
                        row.rule=EditorGUILayout.TextField("Rule / native warning label",row.rule);
                        row.graphPath=EditorGUILayout.TextField("Graph path",row.graphPath);
                        row.nodeIds=EditorGUILayout.TextField("Node GUIDs",row.nodeIds);
                        row.message=EditorGUILayout.TextField("Exact observed message",row.message);
                    }
                    if(EditorGUI.EndChangeCheck() && !frozen)data.baselineInspectionComplete=false;
                    if(GUILayout.Button("Locate diagnostic nodes"))Locate(row.graphPath,row.nodeIds);
                    var review=(ReviewResult)EditorGUILayout.EnumPopup("Human review",row.review);
                    if(review!=row.review)
                    {
                        row.review=review;
                        row.matchId=review==ReviewResult.FalseAlarm?ExperimentImport.NextId(data,"F"):"";
                    }
                    DrawMatch(row);
                    if(!frozen && GUILayout.Button("Remove baseline entry")) {data.observations.RemoveAt(i);i--;data.baselineInspectionComplete=false;}
                }
            }
            EditorGUILayout.Space();EditorGUILayout.LabelField("3. Comparison (unique reviewed problems)",EditorStyles.boldLabel);
            var error=ExperimentEvaluation.Validate(data);
            if(error!=null) EditorGUILayout.HelpBox(error,MessageType.Warning);
            else
            {
                Counts("Unity baseline",ExperimentEvaluation.Count(data,"Unity Predictive Debugging"));
                Counts("Graph Analyzer",ExperimentEvaluation.Count(data,"Thesis plugin"));
                Counts("Baseline + plugin (deduplicated)",ExperimentEvaluation.Count(data,null));
                EditorGUILayout.Space();EditorGUILayout.LabelField("4. Coverage of labeled problems",EditorStyles.boldLabel);
                foreach(var issue in data.truth)
                {
                    EditorGUILayout.LabelField(issue.id+" | "+ExperimentEvaluation.Outcome(data,issue.id),EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(issue.description,EditorStyles.wordWrappedLabel);
                    EditorGUILayout.LabelField(issue.graphPath+" | "+issue.nodeIds,EditorStyles.wordWrappedMiniLabel);
                }
                if(GUILayout.Button("Export reviewed comparison CSV"))ExportReviewed();
            }
            EditorGUILayout.HelpBox("TP/FP count unique reviewed IDs, not raw warnings. Recall uses all labeled problems. False-discovery share = FP/(TP+FP); it is NOT FP/(FP+TN). N/A means a zero denominator.",MessageType.Info);
            EditorGUILayout.LabelField($"Plugin snapshot only: extraction {data.snapshot.extractionMs:F3} ms; analysis {data.snapshot.analysisMs:F3} ms");
            EditorGUILayout.LabelField("Baseline and combined runtime: NOT MEASURED. No runtime improvement claim.",EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndScrollView();
        }
        void DrawLocation(ref string graphPath,ref string nodeIds)
        {
            var graphs=data.snapshot.graphs;
            var options=new[]{"Select graph..."}.Concat(graphs.Select(g=>g.path)).ToArray();
            var chosenPath=graphPath;
            int current=graphs.FindIndex(g=>g.path==chosenPath)+1;
            int selected=EditorGUILayout.Popup("Graph",current,options);
            if(selected!=current){graphPath=selected==0?"":graphs[selected-1].path;nodeIds="";}
            chosenPath=graphPath;
            var graph=graphs.FirstOrDefault(g=>g.path==chosenPath);
            if(graph==null)return;
            var ids=ExperimentEvaluation.Split(nodeIds).ToList();
            var available=graph.nodes.Where(n=>!ids.Contains(n.id)).ToList();
            int add=EditorGUILayout.Popup("Add affected node",0,new[]{"Select a node..."}.Concat(available.Select(NodeLabel)).ToArray());
            if(add>0)ids.Add(available[add-1].id);
            for(int i=0;i<ids.Count;i++)
            {
                var id=ids[i];var node=graph.nodes.FirstOrDefault(n=>n.id==id);
                using(new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(node==null?"Missing node: "+id:NodeLabel(node),EditorStyles.wordWrappedLabel);
                    if(GUILayout.Button("Locate",GUILayout.Width(55)))Locate(graphPath,id);
                    if(GUILayout.Button("Remove",GUILayout.Width(65))){ids.RemoveAt(i);i--;}
                }
            }
            nodeIds=string.Join(";",ids);
            if(ids.Count==0)EditorGUILayout.HelpBox("Choose the node(s) involved in the labeled problem. No node is selected automatically from analyzer findings.",MessageType.Info);
        }
        static string NodeLabel(Node node)
        {
            var title=(node.type??"Node").Split('.').Last();
            return title+" ("+node.x.ToString("0.#",CultureInfo.InvariantCulture)+", "+node.y.ToString("0.#",CultureInfo.InvariantCulture)+") ["+node.id+"]";
        }
        void Locate(string graphPath,string ids)
        {
            var graph=data.snapshot.graphs.FirstOrDefault(g=>g.path==graphPath);
            if(graph==null)return;
            try{ScriptGraphNavigator.Show(graph,ExperimentEvaluation.Split(ids).ToList(),false);}
            catch(Exception ex){status="Could not locate nodes: "+ex.Message;}
        }
        void DrawMatch(ObservedDiagnostic row)
        {
            if(row.review==ReviewResult.Pending)
            {EditorGUILayout.LabelField("Review this diagnostic before assigning a problem.",EditorStyles.wordWrappedLabel);return;}
            if(row.review==ReviewResult.TrueProblem)
            {
                var candidates=data.truth.Where(t=>!string.IsNullOrWhiteSpace(t.id) && t.graphPath==row.graphPath &&
                    ExperimentEvaluation.Split(t.nodeIds).Intersect(ExperimentEvaluation.Split(row.nodeIds)).Any()).ToList();
                var options=new[]{"Select labeled problem..."}.Concat(candidates.Select(t=>t.id+" | "+t.description)).ToArray();
                int current=candidates.FindIndex(t=>t.id==row.matchId)+1;
                int selected=EditorGUILayout.Popup("Matches problem",current,options);
                if(selected!=current)row.matchId=selected==0?"":candidates[selected-1].id;
                if(current==0 && !string.IsNullOrEmpty(row.matchId))EditorGUILayout.HelpBox("Previous match is no longer available: "+row.matchId+". Select an overlapping labeled problem.",MessageType.Warning);
                if(candidates.Count==0)EditorGUILayout.HelpBox("No overlapping labeled problem. Add and describe a problem independently, or reconsider this review.",MessageType.Info);
            }
            else
            {
                EditorGUILayout.LabelField("False-alarm ID: "+row.matchId);
                var peers=data.observations.Where(o=>!ReferenceEquals(o,row) && o.review==ReviewResult.FalseAlarm &&
                    !string.IsNullOrWhiteSpace(o.matchId) && o.graphPath==row.graphPath &&
                    ExperimentEvaluation.CanonicalNodes(o.nodeIds)==ExperimentEvaluation.CanonicalNodes(row.nodeIds)).Select(o=>o.matchId).Distinct().ToList();
                int choice=EditorGUILayout.Popup("Same false alarm as",0,new[]{"Keep current ID"}.Concat(peers).ToArray());
                if(choice>0)row.matchId=peers[choice-1];
                if(GUILayout.Button("Assign separate false-alarm ID"))row.matchId=ExperimentImport.NextId(data,"F");
                EditorGUILayout.LabelField("Share an ID only when messages describe the same false alarm, not merely the same node.",EditorStyles.wordWrappedMiniLabel);
            }
        }
        void ImportComparison()
        {
            var path=EditorUtility.OpenFilePanel("Import captured graph comparison","","json");if(string.IsNullOrEmpty(path))return;
            try
            {
                var imported=ExperimentImport.FromComparison(JsonUtility.FromJson<ComparisonSnapshot>(File.ReadAllText(path)),Path.GetFileName(path));
                if(data.snapshot!=null && !EditorUtility.DisplayDialog("Import comparison","Replace current in-memory work? Save it first if needed.","Replace","Cancel"))return;
                data=imported;scroll=Vector2.zero;
                status="Imported "+data.importedBaseline.findings.Count+" Unity and "+data.snapshot.findings.Count+" plugin diagnostics. All reviews are Pending; no ground truth was generated.";
            }
            catch(Exception ex){status="Import failed: "+ex.Message;}
        }
        static void Counts(string label,ExperimentCounts c)
        {
            EditorGUILayout.LabelField(label,EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"Raw: {c.raw} | TP: {c.tp} | FP: {c.fp} | FN: {c.fn}");
            EditorGUILayout.LabelField($"Precision: {Ratio(c.Precision)} | Recall: {Ratio(c.Recall)} | False discoveries: {Ratio(c.FalseDiscovery)}");
        }
        static string Ratio(double value) {return value<0?"N/A":value.ToString("P1");}
        void ExportReviewed()
        {
            var path=EditorUtility.SaveFilePanel("Export reviewed comparison","","thesis-quality-comparison","csv");
            if(string.IsNullOrEmpty(path))return;
            try{ExperimentEvaluation.ExportCsv(data,path);status="Saved reviewed issue-level comparison: "+path;}
            catch(Exception ex){status=ex.Message;}
        }
        void ImportLatest()
        {
            if(DiagnosticLayers.Latest==null) {status="Run an analysis first.";return;}
            if(data.snapshot!=null && !EditorUtility.DisplayDialog("New experiment","Replace the current in-memory experiment? Save it first if needed.","Replace","Cancel")) return;
            var snapshot=JsonUtility.FromJson<AnalysisReport>(JsonUtility.ToJson(DiagnosticLayers.Latest));
            data=new ExperimentData {snapshot=snapshot};
            foreach(var finding in snapshot.findings)
                data.observations.Add(new ObservedDiagnostic {source="Thesis plugin",rule=finding.rule,graphPath=finding.graphPath,nodeIds=string.Join(";",finding.nodeIds),message=finding.message});
            status="Frozen snapshot copied. Review fields are pending; Unity observations must be recorded separately.";
        }
        void Save()
        {
            if(data.snapshot==null) return;
            var path=EditorUtility.SaveFilePanel("Save experiment","","thesis-experiment","json");if(path.Length==0)return;
            try {data.savedUtc=DateTime.UtcNow.ToString("O");File.WriteAllText(path,JsonUtility.ToJson(data,true));status="Saved: "+path;}
            catch(Exception ex) {status=ex.Message;}
        }
        void Load()
        {
            var path=EditorUtility.OpenFilePanel("Load experiment","","json");if(path.Length==0)return;
            if(data.snapshot!=null && !EditorUtility.DisplayDialog("Load experiment","Replace current in-memory work? Save it first if needed.","Replace","Cancel")) return;
            try
            {
                var loaded=JsonUtility.FromJson<ExperimentData>(File.ReadAllText(path));
                if(loaded==null || loaded.schema!="thesis-experiment-1" || loaded.snapshot==null || loaded.truth==null || loaded.observations==null)
                    throw new InvalidDataException("Not a valid experiment JSON.");
                var error=ExperimentImport.SnapshotError(loaded.snapshot);
                if(error!=null || loaded.truth.Any(t=>t==null) || loaded.observations.Any(o=>o==null))throw new InvalidDataException(error??"Invalid experiment entries.");
                if(loaded.importedBaseline!=null)ExperimentImport.FromComparison(new ComparisonSnapshot{unity=loaded.importedBaseline,plugin=loaded.snapshot},"Loaded experiment");
                data=loaded;status="Loaded: "+path;
            }
            catch(Exception ex) {status=ex.Message;}
        }
    }
}
