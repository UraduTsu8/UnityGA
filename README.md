# UnityGA — Graph Analyzer

Unity Editor plugin for static analysis of Unity Visual Scripting graphs.
Master's thesis "Method of Static Analysis of Programs in a Visual Programming Environment",
Igor Sikorsky Kyiv Polytechnic Institute, 2026. Author: Vladyslav Chornii.

The plugin complements Unity's Predictive Debugging with structural analysis of the graph:
a port-level graph model, per-instance expansion of nested graphs, constant propagation
and local barriers for units with unknown side effects. It implements 16 diagnostic rules (SG001–SG016).

## Requirements
- Unity 6 (6.2 or newer)
- Visual Scripting package (com.unity.visualscripting)

## Installation
1. Copy the `Editor` folder to `Assets/GraphAnalyzer/Editor` in your project.
2. Wait for compilation; the `Tools > Graph Analyzer` menu will appear.

## Usage
1. `Tools > Graph Analyzer > Window`.
2. Open a Script Graph and click **Analyze open Script Graph**.
3. Findings appear in the window and on the GRAPH ANALYZER panel in the graph view;
   **Show in Script Graph** selects the nodes. Reports can be exported to JSON/CSV.
