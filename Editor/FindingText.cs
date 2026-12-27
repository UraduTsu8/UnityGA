namespace ThesisAnalyzer
{
    public static class FindingText
    {
        public static string AffectedScope(Finding finding)
        {
            if(finding.relatedLocations.Exists(l=>l.graphPath!=finding.graphPath))return "One finding spans multiple graphs. Use the related-node buttons to inspect each location.";
            if(finding.rule=="SG009")return "One optimization candidate: an earlier assignment and the later assignments that overwrite it.";
            if(finding.rule=="SG008")return "One finding: the variable getter and the action that consumes its value. The control path is separate evidence, not additional defects.";
            if(finding.rule=="SG003" || finding.rule=="SG004")return "One cycle finding can involve several nodes. The node count is not a defect count.";
            return finding.nodeIds.Count==1?"This finding concerns one node.":"This finding concerns "+finding.nodeIds.Count+" nodes.";
        }
        public static string Title(string rule)
        {
            switch(rule) {
                case "SG001":return "Node has no execution path";
                case "SG002":return "Node output is unused";
                case "SG003":return "Circular value dependency";
                case "SG004":return "Possible control-flow loop";
                case "SG005":return "Required input is missing";
                case "SG006":return "Division by constant zero";
                case "SG009":return "Assignment overwritten before use";
                case "SG008":return "Variable may be read before assignment";
                case "SG007":return "Subgraph is not assigned";
                case "SG010":return "Condition is always true or false";
                case "SG011":return "Branch cannot be taken";
                case "SG012":return "Invalid constant arithmetic result";
                case "SG013":return "Member target may be null";
                case "SG014":return "Redundant operation";
                case "SG015":return "Expensive operation in Update or loop";
                case "SG016":return "Custom Event contract mismatch";
                default:return rule;
            }
        }
        public static string Explain(Finding f)
        {
            switch(f.rule) {
                case "SG001":return "No control path reaches this node from the known entry events. Connect its input to the intended flow. An unfinished draft may be intentional.";
                case "SG002":return "This value does not reach an active consumer or graph output. Connect it where needed or remove the unused fragment.";
                case "SG003":return "These nodes may need each other’s result before either can finish. Break the dependency loop or check whether a previous value is cached. Review intentional cycles manually.";
                default:return f.message;
            }
        }
    }
}
