using System;
using System.Collections.Generic;

namespace ThesisAnalyzer
{
    // Single source of the plugin version shown in the UI and written into reports.
    public static class GraphAnalyzerInfo
    {
        public const string Version = "0.17.1";
    }

    [Serializable] public sealed class Node
    {
        public string id, type;
        public string boundaryRole;
        public string variableScope, variableDisplayName, variableNamePort;
        public bool readsVariableUnit, writesVariableUnit;
        public List<string> suppliedValueInputs = new List<string>();
        public List<ValuePortType> valueInputTypes = new List<ValuePortType>();
        public List<ValuePortType> valueOutputTypes = new List<ValuePortType>();
        public List<string> valueInputs = new List<string>();
        public List<string> valueOutputs = new List<string>();
        public string valueOperation, valueOutput, branchCondition, trueOutput, falseOutput;
        public ConstantValue literalValue;
        public List<string> operationInputs = new List<string>();
        public List<InputValue> inputValues = new List<InputValue>();
        public List<string> lazyOutputs = new List<string>();
        public bool frameEvent, loop, unknownEffects;
        // True for Generic (object-typed) arithmetic/comparison: integer operands keep integer semantics.
        public bool genericOperation;
        public string loopBody, memberName, expensiveReason;
        public string nullableOutput, dereferenceInput, guardInput, guardNotNullOutput;
        public bool nullMeansSelf;
        public string eventRole, eventNamePort, eventTarget;
        public int eventArgumentCount;
        public bool entry, boundary, executable;
        public bool zeroDivisor, missingSubgraph;
        public string readsVariable, writesVariable;
        // Control ports of the assignment transition of a variable writer. The core never assumes
        // environment-specific port names; an adapter sets them. Defaults match Unity's Set Variable.
        public string assignInput = "assign", assignedOutput = "assigned";
        // True for a node that calls a nested graph (Unity: SubgraphUnit). Set by the adapter.
        public bool subgraphCall;
        public string infeasibleControlOutput;
        public string numericOperation, numericOutput;
        public float numericLiteral;
        public List<NumericInput> numericInputs = new List<NumericInput>();
        public bool variableFallback;
        public List<ValueRequirement> valueRequirements = new List<ValueRequirement>();
        public List<string> missingRequiredInputs = new List<string>();
        public float x, y;
        public List<string> controlInputs = new List<string>();
        public List<string> controlOutputs = new List<string>();
        public List<ControlTransition> transitions = new List<ControlTransition>();
    }
    [Serializable] public sealed class ValuePortType {public string port, type;}
    [Serializable] public sealed class ConstantValue
    {
        // Unknown is represented by null. No arbitrary objects are evaluated or serialized here.
        public string kind;
        public float number;
        public int integer;
        public bool boolean;
        public string text;
        public static ConstantValue Number(float n){return new ConstantValue{kind="float",number=n};}
        public static ConstantValue Int(int i){return new ConstantValue{kind="int",integer=i};}
        public static ConstantValue Bool(bool b){return new ConstantValue{kind="bool",boolean=b};}
        public static ConstantValue Null(){return new ConstantValue{kind="null"};}
        public static ConstantValue Text(string s){return new ConstantValue{kind="string",text=s};}
    }
    [Serializable] public sealed class InputValue
    {
        public string port;
        public ConstantValue value;
    }
    [Serializable] public sealed class NumericInput
    {
        public string port;
        public bool hasConstant;
        public float constant;
    }
    [Serializable] public sealed class ValueRequirement
    {
        public string input, destination;
        public bool destinationIsControl;
    }
    [Serializable] public sealed class ControlTransition
    {
        public string input, output;
    }
    [Serializable] public sealed class Edge
    {
        public string source, target, sourcePort, targetPort;
        public bool data;
    }
    [Serializable] public sealed class GraphModel
    {
        public string path, assetPath;
        public string parentGraphPath, parentNodeId;
        public bool hasControlPorts;
        public bool variableOrderSupported;
        public List<string> semanticNotes = new List<string>();
        public List<string> initializedVariables = new List<string>();
        public List<Node> nodes = new List<Node>();
        public List<Edge> edges = new List<Edge>();
    }
    [Serializable] public sealed class Finding
    {
        public string source = "Thesis plugin";
        public string rule, severity, graphPath, message;
        public List<string> nodeIds = new List<string>();
        public List<FindingLocation> relatedLocations = new List<FindingLocation>();
        public List<FindingLocation> crossGraphEvidence = new List<FindingLocation>();
        public string evidenceKind;
        public List<Edge> evidenceEdges = new List<Edge>();
        public List<string> evidenceNodeIds = new List<string>();
        public List<string> evidencePorts = new List<string>();
    }
    [Serializable] public sealed class FindingLocation
    {
        public string graphPath, assetPath, nodeId, label;
    }
    [Serializable] public sealed class AnalysisReport
    {
        public string analyzerVersion = GraphAnalyzerInfo.Version;
        public string utc, unityVersion, visualScriptingVersion;
        public string scope = "ScriptGraphAsset; instance-expanded nested FlowGraphs";
        public string semantics = "Declared control succession; finite float/int/Boolean/string constant propagation and branch pruning; bounded variable (Graph/Flow/Object-self; unmodeled effects are local barriers), null, cost-context and Custom Event analyses. See METHOD_AND_LIMITS.md.";
        public double extractionMs, analysisMs;
        public bool complete = true;
        public List<string> coverageNotes = new List<string>();
        public List<GraphModel> graphs = new List<GraphModel>();
        public List<Finding> findings = new List<Finding>();
    }
}
