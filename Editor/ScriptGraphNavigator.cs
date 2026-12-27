using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;

namespace ThesisAnalyzer
{
    public static class ScriptGraphNavigator
    {
        static int request;
        public static void Show(GraphModel model, IEnumerable<string> nodeIds, bool pluginFinding=true)
        {
            try
            {
                var asset=AssetDatabase.LoadAssetAtPath<ScriptGraphAsset>(model.assetPath);
                if(asset==null) throw new InvalidOperationException("Graph asset moved or deleted. Analyze again.");
                if(model.path!=model.assetPath && !model.path.StartsWith(model.assetPath+"/",StringComparison.Ordinal))
                    throw new InvalidOperationException("Invalid graph location. Analyze again.");
                var reference=GraphReference.New(asset,true);
                var graph=asset.graph;
                var suffix=model.path.Substring(model.assetPath.Length).Trim('/');
                if(suffix.Length>0)
                    foreach(var part in suffix.Split('/'))
                    {
                        var sub=graph.units.OfType<SubgraphUnit>().SingleOrDefault(u=>u.guid.ToString()==part);
                        if(sub==null || sub.nest.graph==null)
                            throw new InvalidOperationException("Nested graph changed. Analyze again.");
                        reference=reference.ChildReference(sub,true);
                        graph=sub.nest.graph;
                    }
                var ids=new HashSet<string>(nodeIds);
                if(pluginFinding) {DiagnosticLayers.SetVisible(true);DiagnosticLayers.CollapseForNavigation();}
                var units=graph.units.Where(u=>ids.Contains(u.guid.ToString())).Cast<IGraphElement>().ToArray();
                if(units.Length!=ids.Count || units.Length==0)
                    throw new InvalidOperationException("Some nodes were removed or changed. Analyze again.");
                GraphWindow.OpenActive(reference);
                var window=GraphWindow.active;
                if(window==null) throw new InvalidOperationException("Script Graph window did not open.");
                int token=++request;
                if(!pluginFinding)window.graphInspectorEnabled=true;
                window.Focus(); window.Repaint();
                // Let the actual editor canvas initialize before selecting and framing.
                EditorApplication.delayCall += () => Select(window, reference, units, token, 0, pluginFinding);
            }
            catch(Exception ex) {Fail(ex);}
        }
        static void Select(GraphWindow window,GraphReference reference,IGraphElement[] units,int token,int attempt,bool pluginFinding)
        {
            if(token!=request || window==null) return;
            try
            {
                var context=window.context as FlowGraphContext;
                if(context==null || !Equals(context.reference,reference))
                {
                    if(attempt>=10) throw new InvalidOperationException("Script Graph context is not ready. Click Show in Script Graph again.");
                    EditorApplication.delayCall += () => Select(window,reference,units,token,attempt+1,pluginFinding);
                    return;
                }
                var canvas=context.canvas;
                // Use the graph canvas GUI queue, not EditorApplication.delayCall,
                // for widget measurement and viewport changes.
                Action guiAction = null;
                guiAction = () =>
                {
                    canvas.delayCall -= guiAction;
                    if(token!=request || window==null) return;
                    try
                    {
                        if(!Equals(window.context?.reference,reference)) return;
                        if(Event.current==null)
                            throw new InvalidOperationException("Canvas callback has no GUI event. Please send the Console stack trace.");
                        canvas.selection.Clear();
                        foreach(var unit in units) canvas.selection.Add(unit);
                        canvas.ViewElements(units);
                        if(pluginFinding)
                        {
                            // The floating panel is collapsed; frame centrally without the old side offset.
                            var area=GraphGUI.CalculateArea(units.Select(u=>canvas.Widget(u)));
                            var pixels=canvas.viewport.size*canvas.zoom;
                            var zoom=Mathf.Clamp(Mathf.Min((pixels.x-80)/(area.width+60),(pixels.y-80)/(area.height+60)),GraphGUI.MinZoom,1f);
                            canvas.TweenViewport(area.center,zoom,.15f);
                        }
                        window.Repaint();
                    }
                    catch(Exception ex) { EditorApplication.delayCall += () => Fail(ex); }
                };
                canvas.delayCall += guiAction;
                window.Repaint();
            }
            catch(Exception ex) {Fail(ex);}
        }
        static void Fail(Exception ex)
        {
            Debug.LogException(ex);
            EditorUtility.DisplayDialog("Script Graph navigation",ex.Message,"OK");
        }
    }
}
