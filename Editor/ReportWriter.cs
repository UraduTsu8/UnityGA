using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace ThesisAnalyzer
{
    public static class ReportWriter
    {
        public static void Json(AnalysisReport report,string path)
        {
            File.WriteAllText(path,JsonUtility.ToJson(report,true),new UTF8Encoding(false));
        }
        public static void Csv(AnalysisReport report,string path)
        {
            var text=new StringBuilder("rule,severity,graph_path,node_ids,message,related_locations\r\n");
            foreach(var item in report.findings)
                text.AppendLine(string.Join(",",Q(item.rule),Q(item.severity),Q(item.graphPath),Q(string.Join(";",item.nodeIds)),Q(item.message),Q(string.Join(";",item.relatedLocations.Select(l=>l.graphPath+" :: "+l.nodeId)))));
            File.WriteAllText(path,text.ToString(),new UTF8Encoding(true));
        }
        static string Q(string value)
        {
            value=value ?? "";
            // Prevent spreadsheet formula execution when opening user-controlled asset names.
            if(value.Length>0 && "=+-@\t\r\n".IndexOf(value[0])>=0) value="'"+value;
            return "\""+value.Replace("\"","\"\"")+"\"";
        }
    }
}
