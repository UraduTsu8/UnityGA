using System;
using UnityEditor;
using UnityEngine;

namespace ThesisAnalyzer
{
    // One place for everything that is not needed to analyze a graph: self-tests of the plugin,
    // demo graphs and the tools used for the thesis experiments.
    public sealed class DeveloperWindow : EditorWindow
    {
        Vector2 scroll;
        bool showIndividualTests;

        public static void Open()
        {
            GetWindow<DeveloperWindow>("Graph Analyzer · Developer").minSize = new Vector2(420, 380);
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("Developer tools", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("For testing the plugin and reproducing the thesis experiments. Not needed to analyze your graphs.",
                EditorStyles.wordWrappedMiniLabel);
            DeveloperMode.Enabled = EditorGUILayout.ToggleLeft("Developer mode (extra sections in the analyzer window and panel)", DeveloperMode.Enabled);

            Section("Plugin validation");
            Command("Run All Validation", "Unit tests, 70 demo graphs, stock-unit cases and benchmark generator checks.", ValidationSuite.Run);
            showIndividualTests = EditorGUILayout.Foldout(showIndividualTests, "Individual test groups", true);
            if (showIndividualTests)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    Command("Core self tests", null, AnalyzerSelfTests.Run);
                    Command("Extended rule tests", null, ExtendedRuleTests.Run);
                    Command("Variable order tests", null, VariableOrderTests.Run);
                    Command("Numeric constant tests", null, NumericConstantTests.Run);
                    Command("Redundant assignment tests", null, RedundantAssignmentTests.Run);
                    Command("Semantic analysis tests", null, SemanticAnalysisTests.Run);
                    Command("Nested control tests", null, NestedControlTests.Run);
                    Command("Interprocedural tests", null, InterproceduralTests.Run);
                    Command("0.17 tests", null, () => Release017Tests.Run());
                    Command("Comparison tests", null, ExperimentSelfTests.Run);
                    Command("Validate rule demo suite", null, ExtendedRuleTests.ValidateDemos);
                    Command("Validate semantic demo suite", null, SemanticDemoBuilder.Validate);
                    Command("Validate nested demo suite", null, NestedDemoBuilder.Validate);
                    Command("Validate interprocedural demo suite", null, InterproceduralDemoBuilder.Validate);
                    Command("Validate 0.17 stock-unit cases", null, () => Release017Tests.ValidateUnits());
                    Command("Benchmark generator self-check", null, BenchmarkCorpus.SelfCheck);
                }
            }

            Section("Demo graphs");
            Command("Create rule demo graphs (48)", "Small graphs with one defect or one correct case per rule.", DemoBuilder.Create);
            Command("Create semantic demo graphs (22)", "Constant conditions, null checks, Custom Events and other semantic cases.", SemanticDemoBuilder.Create);

            Section("Thesis experiments");
            Command("Labeled benchmark", "Generate the labeled corpus, run Unity Predictive Debugging and the plugin, export metrics.", BenchmarkWindow.Open);
            Command("Generate default corpus", "Seed 20261014, scales S/M/L/XL, profiles core and api.", BenchmarkCorpus.GenerateDefault);
            Command("Batch timing", "Repeated timing of selected graphs.", BatchExperimentWindow.Open);
            Command("Manual labeling (experiment comparison)", "Label problems in a real graph and compute precision/recall.", ExperimentWindow.Open);
            Command("Compare with Unity diagnostics", "Both sources for the open graph side by side.", ComparisonWindow.Open);
            Command("Unity baseline diagnostics", "Original Unity Predictive Debugging messages for the open graph.", NativeDiagnosticsWindow.Open);
            EditorGUILayout.EndScrollView();
        }

        static void Section(string title)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        static void Command(string label, string hint, Action action)
        {
            if (GUILayout.Button(new GUIContent(label, hint)))
            {
                // Defer so that dialogs and new windows do not run inside this window's layout pass.
                EditorApplication.delayCall += () =>
                {
                    try
                    {
                        action();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                        EditorUtility.DisplayDialog(label, "Failed: " + exception.Message + "\nSee Console for details.", "OK");
                    }
                };
            }
            if (!string.IsNullOrEmpty(hint))
                EditorGUILayout.LabelField(hint, EditorStyles.wordWrappedMiniLabel);
        }
    }
}
