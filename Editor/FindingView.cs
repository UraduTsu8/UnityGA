using System;
using System.Collections.Generic;
using System.Linq;
namespace ThesisAnalyzer
{
    public static class FindingView
    {
        // Navigation context is separate from diagnostic evidence and never adds issues.
        public static IEnumerable<FindingLocation> NavigationLocations(Finding finding)
        {
            var locations=finding.relatedLocations.Concat(finding.crossGraphEvidence).ToList();
            foreach(var location in locations.ToArray())
            {
                var path=location.graphPath;
                var root=location.assetPath;
                if(string.IsNullOrEmpty(root)||string.IsNullOrEmpty(path))continue;
                while(path.StartsWith(root+"/",StringComparison.Ordinal))
                {
                    int slash=path.LastIndexOf('/');
                    var id=path.Substring(slash+1);
                    if(!Guid.TryParse(id,out var guid))break;
                    path=path.Substring(0,slash);
                    locations.Add(new FindingLocation{graphPath=path,assetPath=root,nodeId=id,label="Containing Subgraph (navigation context)"});
                }
            }
            return locations.Where(l=>!string.IsNullOrEmpty(l.nodeId))
                .GroupBy(l=>new{l.graphPath,l.nodeId}).Select(g=>g.First());
        }
        public static IEnumerable<Finding> ForGraph(IEnumerable<Finding> findings,string path)
        {
            foreach(var f in findings)
            {
                var locations=NavigationLocations(f).Where(l=>l.graphPath==path).ToArray();
                if(f.graphPath!=path&&locations.Length==0)continue;
                // Keep ordinary local selection focused; include expression evidence for boundary findings.
                bool cross=f.relatedLocations.Concat(f.crossGraphEvidence).Any(l=>l.graphPath!=path);
                var ids=(f.graphPath==path?f.nodeIds: new List<string>())
                    .Concat(cross?locations.Select(l=>l.nodeId):f.relatedLocations.Where(l=>l.graphPath==path).Select(l=>l.nodeId))
                    .Distinct().ToList();
                yield return new Finding{source=f.source,rule=f.rule,severity=f.severity,graphPath=path,message=f.message,
                    nodeIds=ids,relatedLocations=f.relatedLocations,crossGraphEvidence=f.crossGraphEvidence,
                    evidenceKind=f.evidenceKind,evidenceNodeIds=f.graphPath==path?f.evidenceNodeIds:f.crossGraphEvidence.Where(l=>l.graphPath==path).Select(l=>l.nodeId).Distinct().ToList(),
                    evidencePorts=f.graphPath==path?f.evidencePorts:new List<string>(),evidenceEdges=f.graphPath==path?f.evidenceEdges:new List<Edge>()};
            }
        }
    }
}
