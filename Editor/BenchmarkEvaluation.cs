using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ThesisAnalyzer
{
    // Ground truth produced by the benchmark generator. Labels describe what was injected by
    // construction; they are never derived from analyzer or Unity diagnostics.
    [Serializable] public sealed class BenchmarkDefect
    {
        public string id="", kind="", description="", graphPath="";
        public List<string> nodeIds=new List<string>();
        // Plugin rules that diagnose this defect class. Unity messages are matched by location only.
        public List<string> acceptedRules=new List<string>();
    }
    // Negative control: a fragment that resembles a defect but is correct by construction.
    [Serializable] public sealed class BenchmarkControl
    {
        public string id="", kind="", description="", graphPath="";
        public List<string> nodeIds=new List<string>();
    }
    [Serializable] public sealed class BenchmarkTruth
    {
        public string schema="graph-benchmark-truth-1";
        public string generatorVersion="", assetPath="", profile="", scaleLabel="";
        public int multiplicity, seed, rootNodeCount, totalNodeCount, fillerUnits;
        public List<BenchmarkDefect> defects=new List<BenchmarkDefect>();
        public List<BenchmarkControl> controls=new List<BenchmarkControl>();
    }
    [Serializable] public sealed class BenchmarkManifest
    {
        public string schema="graph-benchmark-manifest-1";
        public string createdUtc="", generatorVersion="", folder="";
        public int seed;
        public List<string> truthFiles=new List<string>();
    }

    [Serializable] public sealed class BenchmarkTimingSample
    {
        public int repetition;
        public string order="";
        public double unityMs, pluginExtractionMs, pluginAnalysisMs, pluginTotalMs, combinedMs;
    }
    [Serializable] public sealed class BenchmarkDefectOutcome
    {
        public string id="", kind="";
        public bool unity, plugin, unityWarningsOnly, pluginWarningsOnly;
        public string outcome="";
    }
    [Serializable] public sealed class BenchmarkGraphResult
    {
        public string assetPath="", truthPath="", profile="", scaleLabel="";
        public int multiplicity, rootNodes, totalNodes, defects, controls;
        public bool complete=true;
        public string error="";
        public List<string> coverageNotes=new List<string>();
        public List<Finding> unityFindings=new List<Finding>();
        public List<Finding> pluginFindings=new List<Finding>();
        public List<BenchmarkDefectOutcome> outcomes=new List<BenchmarkDefectOutcome>();
        public List<BenchmarkTimingSample> timings=new List<BenchmarkTimingSample>();
    }
    [Serializable] public sealed class BenchmarkRunReport
    {
        public string schema="graph-benchmark-run-1";
        public string protocol="Generated labeled corpus. Labels come from the generator, not from diagnostics. "+
            "A diagnostic is a true positive when it lies in the same graph and shares a node with a labeled defect; "+
            "plugin diagnostics must additionally carry a rule accepted for that defect class. Unity diagnostics are matched by location only. "+
            "Each labeled defect is counted once per source. Unmatched diagnostics are false positives, deduplicated per source by graph and node set. "+
            "Combined = Unity baseline plus plugin (union of detections; false positives deduplicated by graph and node set across sources). "+
            "Timing: Unity time sums analyser invalidation and per-unit warning enumeration over root and nested contexts; plugin time is ReadAndAnalyze; combined time is their sequential sum. Warmups are discarded and source order alternates.";
        public string startedUtc="", finishedUtc="", unityVersion="", visualScriptingVersion="", operatingSystem="", processor="", analyzerVersion="";
        public int warmups, repetitions;
        public bool cancelled;
        public List<BenchmarkGraphResult> graphs=new List<BenchmarkGraphResult>();
    }

    public sealed class BenchmarkScore
    {
        public int raw, considered, tp, fp, fn, fpOnLabeled;
        public readonly HashSet<string> matched=new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> falseKeys=new HashSet<string>(StringComparer.Ordinal);
        public double Precision=>tp+fp==0?-1:(double)tp/(tp+fp);
        public double Recall=>tp+fn==0?-1:(double)tp/(tp+fn);
        public double F1{get{var p=Precision;var r=Recall;return p<0||r<0||p+r==0?-1:2*p*r/(p+r);}}
        public double FalseDiscovery=>tp+fp==0?-1:(double)fp/(tp+fp);
        public void Add(BenchmarkScore other)
        {
            raw+=other.raw;considered+=other.considered;tp+=other.tp;fp+=other.fp;fn+=other.fn;fpOnLabeled+=other.fpOnLabeled;
        }
    }

    public static class BenchmarkEvaluation
    {
        public const string Unity="Unity Predictive Debugging", Plugin="Thesis plugin", Combined="Unity + plugin";

        public static bool Considered(Finding f,bool includeInfo)
        {
            return includeInfo || !string.Equals(f.severity,"Info",StringComparison.OrdinalIgnoreCase);
        }
        static bool Overlap(IEnumerable<string> a,IEnumerable<string> b)
        {
            var set=new HashSet<string>(a??Enumerable.Empty<string>(),StringComparer.Ordinal);
            return (b??Enumerable.Empty<string>()).Any(set.Contains);
        }
        public static bool Matches(Finding f,BenchmarkDefect d,bool plugin)
        {
            if(f==null || d==null || f.graphPath!=d.graphPath || !Overlap(f.nodeIds,d.nodeIds))return false;
            return !plugin || d.acceptedRules.Contains(f.rule);
        }
        public static string LocationKey(Finding f)
        {
            return f.graphPath+"|"+string.Join(";",(f.nodeIds??new List<string>()).Distinct().OrderBy(x=>x,StringComparer.Ordinal));
        }
        public static BenchmarkScore Score(BenchmarkTruth truth,IEnumerable<Finding> findings,bool plugin,bool includeInfo)
        {
            var score=new BenchmarkScore();
            foreach(var f in findings??Enumerable.Empty<Finding>())
            {
                score.raw++;
                if(!Considered(f,includeInfo))continue;
                score.considered++;
                var hits=truth.defects.Where(d=>Matches(f,d,plugin)).Select(d=>d.id).ToArray();
                if(hits.Length>0){foreach(var id in hits)score.matched.Add(id);continue;}
                if(score.falseKeys.Add(LocationKey(f)) && truth.defects.Any(d=>d.graphPath==f.graphPath && Overlap(f.nodeIds,d.nodeIds)))score.fpOnLabeled++;
            }
            score.tp=score.matched.Count;score.fn=truth.defects.Count-score.tp;score.fp=score.falseKeys.Count;
            return score;
        }
        public static BenchmarkScore Union(BenchmarkTruth truth,BenchmarkScore unity,BenchmarkScore plugin)
        {
            var score=new BenchmarkScore{raw=unity.raw+plugin.raw,considered=unity.considered+plugin.considered};
            score.matched.UnionWith(unity.matched);score.matched.UnionWith(plugin.matched);
            score.falseKeys.UnionWith(unity.falseKeys);score.falseKeys.UnionWith(plugin.falseKeys);
            score.tp=score.matched.Count;score.fn=truth.defects.Count-score.tp;score.fp=score.falseKeys.Count;
            score.fpOnLabeled=truth.defects.Count==0?0:score.falseKeys.Count(k=>truth.defects.Any(d=>k.StartsWith(d.graphPath+"|",StringComparison.Ordinal)
                && Overlap(k.Substring(d.graphPath.Length+1).Split(';'),d.nodeIds)));
            return score;
        }
        public static string Outcome(bool unity,bool plugin){return unity?(plugin?"Both":"Unity only"):(plugin?"Plugin only":"Missed by both");}

        public static List<BenchmarkDefectOutcome> Outcomes(BenchmarkTruth truth,List<Finding> unity,List<Finding> plugin)
        {
            var all=new[]{Score(truth,unity,false,true),Score(truth,plugin,true,true),Score(truth,unity,false,false),Score(truth,plugin,true,false)};
            return truth.defects.Select(d=>new BenchmarkDefectOutcome{id=d.id,kind=d.kind,unity=all[0].matched.Contains(d.id),plugin=all[1].matched.Contains(d.id),
                unityWarningsOnly=all[2].matched.Contains(d.id),pluginWarningsOnly=all[3].matched.Contains(d.id),
                outcome=Outcome(all[0].matched.Contains(d.id),all[1].matched.Contains(d.id))}).ToList();
        }

        // Pure validation of a truth file against the graph models extracted from the same asset.
        public static string ValidateTruth(BenchmarkTruth truth,AnalysisReport extracted)
        {
            if(truth==null || truth.schema!="graph-benchmark-truth-1")return "Not a benchmark truth file.";
            if(extracted==null)return "No extraction for "+truth.assetPath;
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var label in truth.defects.Select(d=>new{d.id,d.graphPath,d.nodeIds}).Concat(truth.controls.Select(c=>new{c.id,c.graphPath,c.nodeIds})))
            {
                if(string.IsNullOrWhiteSpace(label.id) || !ids.Add(label.id))return "Duplicate or empty label ID in "+truth.assetPath;
                var graph=extracted.graphs.FirstOrDefault(g=>g.path==label.graphPath);
                if(graph==null)return label.id+": graph "+label.graphPath+" not found.";
                if(label.nodeIds.Count==0 || label.nodeIds.Any(id=>!graph.nodes.Any(n=>n.id==id)))return label.id+": labeled node not found in extracted graph.";
            }
            return null;
        }

        static string N(double value){return value<0?"N/A":value.ToString("0.####",CultureInfo.InvariantCulture);}
        static string Q(string value)
        {
            value=value??"";
            if(value.Length>0 && "=+-@\t\r\n".IndexOf(value[0])>=0)value="'"+value;
            return "\""+value.Replace("\"","\"\"")+"\"";
        }
        static string Mean(IEnumerable<double> values){var a=values.ToArray();return a.Length==0?"":a.Average().ToString("0.###",CultureInfo.InvariantCulture);}
        static string Median(IEnumerable<double> values)
        {
            var a=values.OrderBy(x=>x).ToArray();if(a.Length==0)return "";
            var m=a.Length%2==1?a[a.Length/2]:(a[a.Length/2-1]+a[a.Length/2])/2.0;return m.ToString("0.###",CultureInfo.InvariantCulture);
        }
        static string Sd(IEnumerable<double> values)
        {
            var a=values.ToArray();if(a.Length<2)return "";
            var mean=a.Average();return Math.Sqrt(a.Select(x=>(x-mean)*(x-mean)).Sum()/(a.Length-1)).ToString("0.###",CultureInfo.InvariantCulture);
        }

        sealed class Row{public string profile,scale;public int graphs,nodes,defects;public BenchmarkScore unity=new BenchmarkScore(),plugin=new BenchmarkScore(),combined=new BenchmarkScore();}

        // Writes metrics, per-kind detection and timing tables used directly in the thesis.
        public static void ExportCsv(BenchmarkRunReport report,Func<string,BenchmarkTruth> loadTruth,string folder,string stem)
        {
            foreach(var includeInfo in new[]{true,false})
            {
                var mode=includeInfo?"all":"warnings";
                var rows=new Dictionary<string,Row>(StringComparer.Ordinal);
                var b=new StringBuilder("record_type,severity_mode,profile,scale,asset_path,graphs,nodes,labeled_defects,source,raw,considered,tp,fp,fn,fp_on_labeled,precision,recall,f1,false_discovery_share\r\n");
                foreach(var g in report.graphs.Where(g=>g.complete))
                {
                    var truth=loadTruth(g.truthPath);if(truth==null)continue;
                    var u=Score(truth,g.unityFindings,false,includeInfo);var p=Score(truth,g.pluginFindings,true,includeInfo);var c=Union(truth,u,p);
                    Emit(b,"graph",mode,g.profile,g.scaleLabel,g.assetPath,1,g.totalNodes,truth.defects.Count,u,p,c);
                    foreach(var key in new[]{g.profile+"|"+g.scaleLabel,"ALL|"+g.scaleLabel,"ALL|ALL"})
                    {
                        if(!rows.TryGetValue(key,out var row)){var parts=key.Split('|');row=new Row{profile=parts[0],scale=parts[1]};rows[key]=row;}
                        row.graphs++;row.nodes+=g.totalNodes;row.defects+=truth.defects.Count;row.unity.Add(u);row.plugin.Add(p);row.combined.Add(c);
                    }
                }
                foreach(var row in rows.Values.OrderBy(r=>r.profile=="ALL"?1:0).ThenBy(r=>r.profile).ThenBy(r=>r.scale=="ALL"?1:0).ThenBy(r=>ScaleOrder(report,r.scale)))
                    Emit(b,row.profile=="ALL"&&row.scale=="ALL"?"overall":"aggregate",mode,row.profile,row.scale,"",row.graphs,row.nodes,row.defects,row.unity,row.plugin,row.combined);
                File.WriteAllText(Path.Combine(folder,stem+"-metrics-"+mode+".csv"),b.ToString(),new UTF8Encoding(true));
            }
            var kinds=new StringBuilder("profile,kind,labeled,unity_detected,plugin_detected,both,unity_only,plugin_only,missed_by_both,unity_detected_warnings_only,plugin_detected_warnings_only\r\n");
            foreach(var group in report.graphs.Where(g=>g.complete).SelectMany(g=>g.outcomes.Select(o=>new{g.profile,o})).GroupBy(x=>x.profile+"|"+x.o.kind).OrderBy(x=>x.Key,StringComparer.Ordinal))
            {
                var o=group.Select(x=>x.o).ToArray();var parts=group.Key.Split('|');
                kinds.AppendLine(string.Join(",",Q(parts[0]),Q(parts[1]),o.Length,o.Count(x=>x.unity),o.Count(x=>x.plugin),o.Count(x=>x.outcome=="Both"),o.Count(x=>x.outcome=="Unity only"),
                    o.Count(x=>x.outcome=="Plugin only"),o.Count(x=>x.outcome=="Missed by both"),o.Count(x=>x.unityWarningsOnly),o.Count(x=>x.pluginWarningsOnly)));
            }
            File.WriteAllText(Path.Combine(folder,stem+"-kinds.csv"),kinds.ToString(),new UTF8Encoding(true));
            var t=new StringBuilder("profile,scale,asset_path,nodes,samples,unity_mean_ms,unity_median_ms,unity_sd_ms,plugin_mean_ms,plugin_median_ms,plugin_sd_ms,plugin_extraction_mean_ms,plugin_analysis_mean_ms,combined_mean_ms,combined_median_ms,overhead_vs_unity_percent,plugin_ms_per_1000_nodes\r\n");
            foreach(var g in report.graphs.Where(g=>g.complete && g.timings.Count>0))
            {
                var s=g.timings;double unity=s.Average(x=>x.unityMs),plugin=s.Average(x=>x.pluginTotalMs);
                t.AppendLine(string.Join(",",Q(g.profile),Q(g.scaleLabel),Q(g.assetPath),g.totalNodes,s.Count,Mean(s.Select(x=>x.unityMs)),Median(s.Select(x=>x.unityMs)),Sd(s.Select(x=>x.unityMs)),
                    Mean(s.Select(x=>x.pluginTotalMs)),Median(s.Select(x=>x.pluginTotalMs)),Sd(s.Select(x=>x.pluginTotalMs)),Mean(s.Select(x=>x.pluginExtractionMs)),Mean(s.Select(x=>x.pluginAnalysisMs)),
                    Mean(s.Select(x=>x.combinedMs)),Median(s.Select(x=>x.combinedMs)),unity<=0?"N/A":(100*plugin/unity).ToString("0.#",CultureInfo.InvariantCulture),
                    g.totalNodes==0?"N/A":(1000*plugin/g.totalNodes).ToString("0.###",CultureInfo.InvariantCulture)));
            }
            File.WriteAllText(Path.Combine(folder,stem+"-timings.csv"),t.ToString(),new UTF8Encoding(true));
        }
        static int ScaleOrder(BenchmarkRunReport report,string scale)
        {
            var g=report.graphs.FirstOrDefault(x=>x.scaleLabel==scale);return g==null?int.MaxValue:g.multiplicity;
        }
        static void Emit(StringBuilder b,string type,string mode,string profile,string scale,string asset,int graphs,int nodes,int defects,BenchmarkScore u,BenchmarkScore p,BenchmarkScore c)
        {
            foreach(var pair in new[]{Tuple.Create(Unity,u),Tuple.Create(Plugin,p),Tuple.Create(Combined,c)})
            {
                var s=pair.Item2;
                b.AppendLine(string.Join(",",Q(type),Q(mode),Q(profile),Q(scale),Q(asset),graphs,nodes,defects,Q(pair.Item1),s.raw,s.considered,s.tp,s.fp,s.fn,s.fpOnLabeled,
                    N(s.Precision),N(s.Recall),N(s.F1),N(s.FalseDiscovery)));
            }
        }
    }
}
