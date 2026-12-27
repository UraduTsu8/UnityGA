using System.Linq;
using UnityEditor;
using UnityEngine;
namespace ThesisAnalyzer
{
    public static class FindingEvidence
    {
        public static void Draw(GraphModel graph,Finding finding)
        {
            if(finding.relatedLocations.Any(l=>l.graphPath!=graph.path) || finding.crossGraphEvidence.Any(l=>l.graphPath!=graph.path))
            {
                EditorGUILayout.LabelField("This finding spans graph boundaries. Selection includes evidence nodes and containing Subgraphs for navigation; these are not separate defects.",EditorStyles.wordWrappedLabel);
                foreach(var group in FindingView.NavigationLocations(finding).GroupBy(l=>l.graphPath))
                {
                    EditorGUILayout.LabelField(group.Key,EditorStyles.wordWrappedMiniLabel);
                    var first=group.First();
                    if(GUILayout.Button("Select related nodes in this graph"))ScriptGraphNavigator.Show(new GraphModel{path=first.graphPath,assetPath=first.assetPath},group.Select(l=>l.nodeId).Distinct());
                }
                if(finding.crossGraphEvidence.Count>0)EditorGUILayout.LabelField((finding.evidenceKind=="constant-expression"||finding.evidenceKind=="overwrite-subgraph"?"Evidence nodes (not one execution path): ":"Possible control path: ")+string.Join(" → ",finding.crossGraphEvidence.Select(l=>l.label+" ["+l.graphPath+"]")),EditorStyles.wordWrappedLabel);
                return;
            }
            if(finding.evidenceNodeIds==null || finding.evidenceNodeIds.Count==0)return;
            var labels=finding.evidenceNodeIds.Select(id=>{
                var node=graph.nodes.FirstOrDefault(n=>n.id==id);
                return node==null?id:(node.type??"Node").Split('.').Last()+" ("+node.x+", "+node.y+")";
            });
            bool subgraph=finding.evidenceKind=="overwrite-subgraph";
            bool assignments=finding.evidenceKind=="assignment-chain";
            bool numeric=finding.evidenceKind=="constant-expression";
            EditorGUILayout.LabelField((subgraph?"Must-overwrite subgraph (not a single path): ":numeric?"Constant divisor expression: ":assignments?"Assignment chain: ":"Possible control path: ")+string.Join(numeric||subgraph?"; ":" → ",labels),EditorStyles.wordWrappedLabel);
            if(numeric || subgraph)EditorGUILayout.LabelField("These nodes explain one finding. They are not separate defects or an execution path.",EditorStyles.wordWrappedMiniLabel);
            if(GUILayout.Button(subgraph?"Select overwrite subgraph":numeric?"Select divisor expression":assignments?"Select assignment chain":"Show control path"))ScriptGraphNavigator.Show(graph,finding.evidenceNodeIds.Concat(finding.nodeIds));
        }
    }
}
