using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;

namespace ThesisAnalyzer
{
    // Main window for ordinary users: analyze a graph, read findings, jump to the nodes.
    // Experiment and test tools are shown only in developer mode (see GraphAnalyzerMenu).
    public sealed class AnalyzerWindow : EditorWindow
    {
        static readonly string[] SeverityTabs = { "All", "Warnings", "Info" };

        ScriptGraphAsset target;
        AnalysisReport report;
        Dictionary<string, GraphModel> graphsByPath = new Dictionary<string, GraphModel>();
        Dictionary<string, Dictionary<string, Node>> nodesByGraph = new Dictionary<string, Dictionary<string, Node>>();
        readonly HashSet<Finding> expanded = new HashSet<Finding>();
        Vector2 scroll;
        string filter = "";
        int severityTab;
        bool showNotes;

        public static void Open()
        {
            GetWindow<AnalyzerWindow>("Graph Analyzer");
        }

        void OnEnable()
        {
            minSize = new Vector2(520, 360);
        }

        void OnGUI()
        {
            DrawHeader();
            DrawAnalyzeControls();
            if (report != null)
            {
                EditorGUILayout.Space(6);
                DrawSummary();
                DrawFindings();
            }
            DrawFooter();
        }

        void DrawHeader()
        {
            EditorGUILayout.LabelField("Graph Analyzer " + GraphAnalyzerInfo.Version, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "Finds structural problems in Script Graphs without running the game. Complements Unity's own graph checks.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(4);
        }

        void DrawAnalyzeControls()
        {
            if (GUILayout.Button("Analyze Open Graph", GUILayout.Height(28)))
            {
                var context = GraphWindow.active == null ? null : GraphWindow.active.context as FlowGraphContext;
                var open = context == null ? null : context.reference.rootObject as ScriptGraphAsset;
                if (open != null)
                {
                    target = open;
                    Run(new[] { target });
                }
                else
                    EditorUtility.DisplayDialog("No graph is open", "Open a Script Graph asset in the Script Graph window first.", "OK");
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                target = (ScriptGraphAsset)EditorGUILayout.ObjectField("Graph", target, typeof(ScriptGraphAsset), false);
                using (new EditorGUI.DisabledScope(target == null))
                    if (GUILayout.Button("Analyze", GUILayout.Width(70)))
                        Run(new[] { target });
            }
            if (GUILayout.Button("Analyze All Graphs in Project"))
            {
                var all = AssetDatabase.FindAssets("t:ScriptGraphAsset", new[] { "Assets" })
                    .Select(guid => AssetDatabase.LoadAssetAtPath<ScriptGraphAsset>(AssetDatabase.GUIDToAssetPath(guid)))
                    .ToArray();
                Run(all);
            }
        }

        void DrawSummary()
        {
            int warnings = report.findings.Count(f => f.severity != "Info");
            int info = report.findings.Count - warnings;
            EditorGUILayout.LabelField(
                "Analyzed " + report.graphs.Count + (report.graphs.Count == 1 ? " graph" : " graphs")
                + " (" + report.graphs.Sum(g => g.nodes.Count) + " nodes): "
                + report.findings.Count + " findings — " + warnings + " warnings, " + info + " info",
                EditorStyles.boldLabel);
            if (DeveloperMode.Enabled)
                EditorGUILayout.LabelField($"Extraction: {report.extractionMs:F3} ms   Analysis: {report.analysisMs:F3} ms", EditorStyles.miniLabel);
            if (!report.complete)
                EditorGUILayout.HelpBox("Some parts of the graph could not be analyzed. See Analysis notes below.", MessageType.Warning);

            using (new EditorGUILayout.HorizontalScope())
            {
                var tabs = new[]
                {
                    SeverityTabs[0] + " (" + report.findings.Count + ")",
                    SeverityTabs[1] + " (" + warnings + ")",
                    SeverityTabs[2] + " (" + info + ")"
                };
                severityTab = GUILayout.Toolbar(severityTab, tabs);
                if (GUILayout.Button("Export…", GUILayout.Width(70)))
                {
                    var menu = new GenericMenu();
                    menu.AddItem(new GUIContent("Report (JSON)"), false, () => Export(true));
                    menu.AddItem(new GUIContent("Findings (CSV)"), false, () => Export(false));
                    menu.ShowAsContext();
                }
            }
            filter = EditorGUILayout.TextField("Search", filter);

            if (report.coverageNotes.Count > 0)
                showNotes = EditorGUILayout.Foldout(showNotes, "Analysis notes (" + report.coverageNotes.Count + ")", true);
        }

        void DrawFindings()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (showNotes)
                foreach (var note in report.coverageNotes)
                    EditorGUILayout.HelpBox(note, report.complete ? MessageType.Info : MessageType.Warning);

            if (report.findings.Count == 0)
                EditorGUILayout.HelpBox("No problems found by the implemented rules. This does not prove the graph is correct.", MessageType.Info);

            foreach (var finding in report.findings.Where(Matches))
                DrawFinding(finding);
            EditorGUILayout.EndScrollView();
        }

        bool Matches(Finding finding)
        {
            if (severityTab == 1 && finding.severity == "Info")
                return false;
            if (severityTab == 2 && finding.severity != "Info")
                return false;
            if (string.IsNullOrEmpty(filter))
                return true;
            var text = finding.rule + " " + FindingText.Title(finding.rule) + " " + finding.graphPath + " " + finding.message;
            return text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void DrawFinding(Finding finding)
        {
            if (!graphsByPath.TryGetValue(finding.graphPath, out var graph))
                return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var icon = EditorGUIUtility.IconContent(finding.severity == "Info" ? "console.infoicon.sml" : "console.warnicon.sml");
                    GUILayout.Label(icon, GUILayout.Width(18), GUILayout.Height(18));
                    EditorGUILayout.LabelField(finding.rule + " · " + FindingText.Title(finding.rule), EditorStyles.boldLabel);
                }
                EditorGUILayout.LabelField(FindingText.Explain(finding), EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField(finding.graphPath, EditorStyles.wordWrappedMiniLabel);

                bool open = expanded.Contains(finding);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Show in Graph", GUILayout.Width(110)))
                        ScriptGraphNavigator.Show(graph, finding.nodeIds);
                    if (GUILayout.Button(open ? "Hide details" : "Details", GUILayout.Width(90)))
                    {
                        if (open)
                            expanded.Remove(finding);
                        else
                            expanded.Add(finding);
                    }
                }
                if (open)
                    DrawDetails(graph, finding);
            }
        }

        void DrawDetails(GraphModel graph, Finding finding)
        {
            var nodes = nodesByGraph[graph.path];
            foreach (var id in finding.nodeIds)
            {
                var label = nodes.TryGetValue(id, out var node)
                    ? (node.type ?? "Node").Split('.').Last() + "   (" + node.x + ", " + node.y + ")"
                    : id;
                EditorGUILayout.LabelField(label, EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.LabelField(FindingText.AffectedScope(finding), EditorStyles.wordWrappedMiniLabel);
            FindingEvidence.Draw(graph, finding);
            if (GUILayout.Button("Copy node IDs", GUILayout.Width(110)))
                EditorGUIUtility.systemCopyBuffer = string.Join("\n", finding.nodeIds);
        }

        void DrawFooter()
        {
            EditorGUILayout.Space(4);
            bool showPanel = EditorGUILayout.ToggleLeft("Show findings panel in the graph window", DiagnosticLayers.Visible);
            if (showPanel != DiagnosticLayers.Visible)
                DiagnosticLayers.SetVisible(showPanel);

            if (!DeveloperMode.Enabled)
                return;
            EditorGUILayout.LabelField("Developer", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Compare with Unity"))
                    ComparisonWindow.Open();
                if (GUILayout.Button("Developer Tools"))
                    DeveloperWindow.Open();
            }
        }

        void Run(IEnumerable<ScriptGraphAsset> assets)
        {
            try
            {
                SetReport(UnityGraphReader.ReadAndAnalyze(assets));
            }
            catch (Exception exception)
            {
                SetReport(null);
                Debug.LogException(exception);
                EditorUtility.DisplayDialog("Analysis failed", exception.Message + "\nSee Console for details.", "OK");
            }
        }

        void SetReport(AnalysisReport value)
        {
            report = value;
            expanded.Clear();
            scroll = Vector2.zero;
            DiagnosticLayers.Publish(report);
            // Lookup tables built once per analysis instead of linear searches on every repaint.
            graphsByPath = new Dictionary<string, GraphModel>();
            nodesByGraph = new Dictionary<string, Dictionary<string, Node>>();
            if (report == null)
                return;
            foreach (var graph in report.graphs)
            {
                if (graphsByPath.ContainsKey(graph.path))
                    continue;
                graphsByPath[graph.path] = graph;
                var nodes = new Dictionary<string, Node>();
                foreach (var node in graph.nodes)
                    nodes[node.id] = node;
                nodesByGraph[graph.path] = nodes;
            }
        }

        void Export(bool json)
        {
            if (report == null)
                return;
            var path = EditorUtility.SaveFilePanel("Export report", "", "graph-analysis", json ? "json" : "csv");
            if (string.IsNullOrEmpty(path))
                return;
            try
            {
                if (json)
                    ReportWriter.Json(report, path);
                else
                    ReportWriter.Csv(report, path);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog("Export failed", exception.Message, "OK");
            }
        }
    }
}
