using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Unity.VisualScripting;
using Button = UnityEngine.UIElements.Button;
using Label = UnityEngine.UIElements.Label;

namespace ThesisAnalyzer
{
    // Floating findings panel inside the Script Graph window. Separate UI only:
    // plugin findings are never injected into Unity's own analyser or warnings.
    [InitializeOnLoad]
    public static class DiagnosticLayers
    {
        const string PanelName = "thesis-diagnostics-source-panel";
        const double RefreshInterval = 0.25;

        static AnalysisReport report;
        static bool visible = true;
        static bool collapsed;
        static int revision;
        static double nextRefresh;
        static readonly Dictionary<GraphWindow, string> rendered = new Dictionary<GraphWindow, string>();

        public static AnalysisReport Latest => report;
        public static bool Visible => visible;

        static DiagnosticLayers()
        {
            EditorApplication.update += Refresh;
            AssemblyReloadEvents.beforeAssemblyReload += RemovePanels;
        }

        public static void Publish(AnalysisReport value)
        {
            report = value;
            Invalidate();
        }

        public static void SetVisible(bool value)
        {
            visible = value;
            Invalidate();
        }

        public static void CollapseForNavigation()
        {
            if (collapsed)
                return;
            collapsed = true;
            Invalidate();
        }

        public static string GraphPath(GraphReference reference)
        {
            var asset = reference?.rootObject as ScriptGraphAsset;
            if (asset == null)
                return null;
            var suffix = string.Join("/", reference.parentElementGuids.Select(g => g.ToString()));
            return AssetDatabase.GetAssetPath(asset) + (suffix.Length == 0 ? "" : "/" + suffix);
        }

        static void Invalidate()
        {
            revision++;
            nextRefresh = 0;
            Refresh();
        }

        static void RemovePanels()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<GraphWindow>())
                window.rootVisualElement.Q<VisualElement>(PanelName)?.RemoveFromHierarchy();
            rendered.Clear();
        }

        static void Refresh()
        {
            if (EditorApplication.timeSinceStartup < nextRefresh)
                return;
            nextRefresh = EditorApplication.timeSinceStartup + RefreshInterval;

            foreach (var dead in rendered.Keys.Where(w => w == null).ToArray())
                rendered.Remove(dead);

            foreach (var window in Resources.FindObjectsOfTypeAll<GraphWindow>())
            {
                if (!visible || report == null)
                {
                    window.rootVisualElement.Q<VisualElement>(PanelName)?.RemoveFromHierarchy();
                    rendered.Remove(window);
                    continue;
                }
                var context = window.context as FlowGraphContext;
                var path = context == null ? null : GraphPath(context.reference);
                var signature = revision + ":" + path;
                if (rendered.TryGetValue(window, out var old) && old == signature
                    && window.rootVisualElement.Q<VisualElement>(PanelName) != null)
                    continue;

                rendered[window] = signature;
                window.rootVisualElement.Q<VisualElement>(PanelName)?.RemoveFromHierarchy();
                var model = report.graphs.FirstOrDefault(g => g.path == path);
                if (model != null)
                    window.rootVisualElement.Add(BuildPanel(model, path));
            }
        }

        static VisualElement BuildPanel(GraphModel model, string path)
        {
            var findings = FindingView.ForGraph(report.findings, path).ToArray();
            var warnings = findings.Count(f => f.severity != "Info");

            var panel = new VisualElement { name = PanelName };
            panel.style.position = Position.Absolute;
            panel.style.right = 8;
            panel.style.top = 42;
            panel.style.width = 350;
            panel.style.maxHeight = Length.Percent(90);
            // Colors follow the editor skin so the panel stays readable in the light theme too.
            bool dark = EditorGUIUtility.isProSkin;
            var textColor = dark ? new Color(.86f, .86f, .88f) : new Color(.10f, .10f, .12f);
            var hintColor = dark ? new Color(.72f, .72f, .76f) : new Color(.30f, .30f, .34f);
            panel.style.backgroundColor = dark ? new Color(.13f, .13f, .15f, .98f) : new Color(.95f, .95f, .96f, .98f);
            panel.style.color = textColor;
            panel.style.borderLeftWidth = 2;
            panel.style.borderLeftColor = new Color(.62f, .53f, .76f);
            panel.style.paddingLeft = 8;
            panel.style.paddingRight = 8;
            panel.style.paddingTop = 6;
            panel.style.paddingBottom = 6;

            var summary = findings.Length == 0
                ? "no findings"
                : findings.Length + (findings.Length == 1 ? " finding" : " findings") + " (" + warnings + " warning" + (warnings == 1 ? "" : "s") + ")";
            panel.Add(new Button(() => { collapsed = !collapsed; Invalidate(); })
            {
                text = "GRAPH ANALYZER · " + summary + "  " + (collapsed ? "+" : "−")
            });
            if (collapsed)
                return panel;

            panel.Add(Text("Analyze again after editing the graph.", hintColor));

            var list = new ScrollView();
            list.style.maxHeight = 340;
            list.style.flexShrink = 1;
            panel.Add(list);
            if (findings.Length == 0)
                list.Add(Text("No plugin findings in this graph.", textColor));
            foreach (var finding in findings)
            {
                var card = new VisualElement();
                card.style.marginTop = 8;
                card.style.paddingBottom = 8;
                var marker = finding.severity == "Info" ? "[info] " : "[warning] ";
                var title = Text(marker + finding.rule + " · " + FindingText.Title(finding.rule), textColor);
                title.style.unityFontStyleAndWeight = FontStyle.Bold;
                card.Add(title);
                card.Add(Text(FindingText.Explain(finding), textColor));
                var ids = finding.nodeIds;
                card.Add(new Button(() => ScriptGraphNavigator.Show(model, ids))
                {
                    text = ids.Count == 1 ? "Select node" : "Select " + ids.Count + " nodes"
                });
                list.Add(card);
            }

            var footer = new VisualElement();
            footer.style.flexDirection = FlexDirection.Row;
            footer.style.marginTop = 6;
            footer.Add(new Button(AnalyzerWindow.Open) { text = "Open analyzer" });
            if (DeveloperMode.Enabled)
                footer.Add(new Button(NativeDiagnosticsWindow.Open) { text = "Unity diagnostics" });
            footer.Add(new Button(() => SetVisible(false)) { text = "Hide panel" });
            panel.Add(footer);
            return panel;
        }

        static Label Text(string value, Color? color)
        {
            var label = new Label(value);
            label.style.whiteSpace = WhiteSpace.Normal;
            if (color.HasValue)
                label.style.color = color.Value;
            return label;
        }
    }
}
