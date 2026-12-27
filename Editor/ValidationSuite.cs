using UnityEditor;
using UnityEngine;

namespace ThesisAnalyzer
{
    public static class ValidationSuite
    {
        [MenuItem("Tools/Graph Analyzer/Developer/Run All Validation", false, 101)]
        public static void Run()
        {
            // Fail at the first failed assertion; do not print a success summary after an exception.
            AnalyzerSelfTests.Run();
            ExtendedRuleTests.Run();
            VariableOrderTests.Run();
            NumericConstantTests.Run();
            RedundantAssignmentTests.Run();
            SemanticAnalysisTests.Run();
            NestedControlTests.Run();
            InterproceduralTests.Run();
            Release017Tests.Run();

            ExtendedRuleTests.ValidateDemos();
            SemanticDemoBuilder.Validate();
            NestedDemoBuilder.Validate();
            InterproceduralDemoBuilder.Validate();
            Release017Tests.ValidateUnits();

            BenchmarkCorpus.SelfCheck();

            Debug.Log("Graph Analyzer: all core checks, 70 serialized stock-node demo cases, the 0.17 stock-unit cases "
                + "and the benchmark generator/scoring checks passed. These are implementation checks, not thesis experiments.");
            EditorUtility.DisplayDialog("Validation passed",
                "All validation commands completed. 70 serialized demo cases, the 0.17 stock-unit cases and the benchmark "
                + "generator checks passed. See Console for individual test counts.", "OK");
        }
    }
}
