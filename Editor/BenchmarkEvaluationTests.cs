using System;
using System.Collections.Generic;
using System.Linq;

namespace ThesisAnalyzer
{
    // Synthetic scoring checks. They test the matching protocol, not analyzer accuracy.
    public static class BenchmarkEvaluationTests
    {
        static Finding F(string rule,string severity,params string[] nodes)
        {return new Finding{rule=rule,severity=severity,graphPath="g",message="m",nodeIds=nodes.ToList()};}
        public static int Run()
        {
            int passed=0;Action<bool,string> check=(ok,label)=>{if(!ok)throw new Exception("FAILED: "+label);passed++;};
            var truth=new BenchmarkTruth();
            truth.defects.Add(new BenchmarkDefect{id="D1",kind="ZeroDivisor",graphPath="g",nodeIds=new List<string>{"div"},acceptedRules=new List<string>{"SG006"}});
            truth.defects.Add(new BenchmarkDefect{id="D2",kind="UnreachableAction",graphPath="g",nodeIds=new List<string>{"set","lit"},acceptedRules=new List<string>{"SG001","SG002"}});
            truth.defects.Add(new BenchmarkDefect{id="D3",kind="MissingCondition",graphPath="g",nodeIds=new List<string>{"if"},acceptedRules=new List<string>{"SG005"}});

            var plugin=new List<Finding>{F("SG006","Warning","div"),F("SG001","Warning","set"),F("SG002","Info","lit"),F("SG014","Info","div"),F("SG002","Info","clean")};
            var p=BenchmarkEvaluation.Score(truth,plugin,true,true);
            check(p.tp==2,"two labeled defects detected once each");
            check(p.fn==1,"undetected defect is a false negative");
            check(p.fp==2,"wrong rule on labeled node and unlabeled node are false positives");
            check(p.fpOnLabeled==1,"wrong-rule finding on labeled node is reported separately");
            check(Math.Abs(p.Precision-0.5)<1e-9 && Math.Abs(p.Recall-2.0/3)<1e-9,"precision and recall");

            var warnings=BenchmarkEvaluation.Score(truth,plugin,true,false);
            check(warnings.considered==2 && warnings.tp==2 && warnings.fp==0,"Info findings excluded in warnings mode");

            var unity=new List<Finding>{F("UNITY","Warning","if"),F("UNITY","Info","if"),F("UNITY","Warning","other")};
            var u=BenchmarkEvaluation.Score(truth,unity,false,true);
            check(u.tp==1 && u.fp==1,"Unity matched by location only; duplicates counted once");

            var c=BenchmarkEvaluation.Union(truth,u,p);
            check(c.tp==3 && c.fn==0,"combined detections are the union");
            check(c.fp==3,"false positives deduplicated by location across sources");

            var shared=BenchmarkEvaluation.Union(truth,BenchmarkEvaluation.Score(truth,new List<Finding>{F("UNITY","Warning","clean")},false,true),p);
            check(shared.fp==2,"same false location from both sources counted once");

            var outcomes=BenchmarkEvaluation.Outcomes(truth,unity,plugin);
            check(outcomes.Single(o=>o.id=="D1").outcome=="Plugin only","plugin-only outcome");
            check(outcomes.Single(o=>o.id=="D3").outcome=="Unity only","unity-only outcome");
            check(outcomes.Single(o=>o.id=="D2").outcome=="Plugin only" && !outcomes.Single(o=>o.id=="D2").unity,"multi-node label");

            var other=new Finding{rule="SG006",severity="Warning",graphPath="other",message="m",nodeIds=new List<string>{"div"}};
            check(!BenchmarkEvaluation.Matches(other,truth.defects[0],true),"different graph path never matches");
            var empty=BenchmarkEvaluation.Score(new BenchmarkTruth(),new List<Finding>(),true,true);
            check(empty.Precision<0 && empty.Recall<0 && empty.F1<0,"zero denominators are N/A");

            var report=new AnalysisReport();var g=new GraphModel{path="g"};
            foreach(var id in new[]{"div","set","lit","if"})g.nodes.Add(new Node{id=id});report.graphs.Add(g);
            check(BenchmarkEvaluation.ValidateTruth(truth,report)==null,"valid truth accepted");
            truth.defects.Add(new BenchmarkDefect{id="D4",graphPath="g",nodeIds=new List<string>{"missing"},acceptedRules=new List<string>{"SG001"}});
            check(BenchmarkEvaluation.ValidateTruth(truth,report)!=null,"missing labeled node rejected");
            truth.defects.RemoveAt(3);
            truth.defects.Add(new BenchmarkDefect{id="D1",graphPath="g",nodeIds=new List<string>{"div"},acceptedRules=new List<string>{"SG006"}});
            check(BenchmarkEvaluation.ValidateTruth(truth,report)!=null,"duplicate label ID rejected");
            return passed;
        }
    }
}
