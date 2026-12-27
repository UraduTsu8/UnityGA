using UnityEditor;

namespace ThesisAnalyzer
{
    // Ordinary users see only the items in this file. Everything for testing the plugin itself,
    // generating demo graphs and running thesis experiments lives under Tools/Graph Analyzer/Developer.
    public static class GraphAnalyzerMenu
    {
        const string Root = "Tools/Graph Analyzer/";
        const string PanelItem = Root + "Show Findings Panel in Graph Window";
        const string DeveloperItem = Root + "Developer Mode";

        [MenuItem(Root + "Open Analyzer", false, 0)]
        static void OpenAnalyzer() { AnalyzerWindow.Open(); }

        [MenuItem(PanelItem, false, 20)]
        static void TogglePanel() { DiagnosticLayers.SetVisible(!DiagnosticLayers.Visible); }

        [MenuItem(PanelItem, true)]
        static bool TogglePanelCheck()
        {
            Menu.SetChecked(PanelItem, DiagnosticLayers.Visible);
            return true;
        }

        [MenuItem(DeveloperItem, false, 21)]
        static void ToggleDeveloperMode() { DeveloperMode.Enabled = !DeveloperMode.Enabled; }

        [MenuItem(DeveloperItem, true)]
        static bool ToggleDeveloperModeCheck()
        {
            Menu.SetChecked(DeveloperItem, DeveloperMode.Enabled);
            return true;
        }

        [MenuItem(Root + "Developer/Developer Tools", false, 100)]
        static void OpenDeveloperTools() { DeveloperWindow.Open(); }
    }

    // Per-user editor preference. Developer mode only adds sections to the windows; it never
    // changes analysis results.
    public static class DeveloperMode
    {
        const string Key = "GraphAnalyzer.DeveloperMode";

        public static bool Enabled
        {
            get { return EditorPrefs.GetBool(Key, false); }
            set { EditorPrefs.SetBool(Key, value); }
        }
    }
}
