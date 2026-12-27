using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Unity.VisualScripting;
namespace ThesisAnalyzer
{
    public static class UnitSemanticsReader
    {
        const string VS="Unity.VisualScripting.";

        // Units without variable effects, matched by full type name so that the list does not
        // depend on optional classes being present in a given Visual Scripting version.
        static readonly HashSet<string> PureUnits=new HashSet<string>(StringComparer.Ordinal)
        {
            VS+"This",VS+"Sequence",VS+"SwitchOnInteger",VS+"SwitchOnString",VS+"SwitchOnEnum",
            VS+"ExclusiveOr",VS+"Equal",VS+"NotEqual"
        };
        // Generic definitions of stock math units (scalar, vector and Generic/object variants).
        // Generic variants dispatch through OperatorUtility; user-defined C# operators are assumed
        // not to access Visual Scripting variables (documented in METHOD_AND_LIMITS.md).
        static readonly HashSet<string> PureMath=new HashSet<string>(StringComparer.Ordinal)
        {
            "Sum`1","Subtract`1","Multiply`1","Divide`1","Modulo`1","Absolute`1","Average`1","Maximum`1","Minimum`1",
            "Normalize`1","Lerp`1","Distance`1","DotProduct`1","CrossProduct`1","MoveTowards`1","PerSecond`1","Angle`1","Project`1","Round`2"
        };
        // Declaring types whose members are assumed not to run user scripts synchronously
        // (no Unity message callbacks, no event invocation). Conservative, extendable list.
        static readonly HashSet<string> SafeTypes=new HashSet<string>(StringComparer.Ordinal)
        {
            "UnityEngine.Transform","UnityEngine.Vector2","UnityEngine.Vector3","UnityEngine.Vector4","UnityEngine.Vector2Int","UnityEngine.Vector3Int",
            "UnityEngine.Quaternion","UnityEngine.Matrix4x4","UnityEngine.Mathf","UnityEngine.Color","UnityEngine.Color32","UnityEngine.Time","UnityEngine.Input",
            "UnityEngine.Debug","UnityEngine.Random","UnityEngine.Rigidbody","UnityEngine.Rigidbody2D","UnityEngine.Physics","UnityEngine.Physics2D",
            "UnityEngine.RaycastHit","UnityEngine.RaycastHit2D","UnityEngine.Ray","UnityEngine.Ray2D","UnityEngine.Bounds","UnityEngine.Rect","UnityEngine.LayerMask",
            "UnityEngine.Collision","UnityEngine.Collision2D","UnityEngine.ContactPoint","UnityEngine.ContactPoint2D","UnityEngine.Collider","UnityEngine.Collider2D",
            "UnityEngine.BoxCollider","UnityEngine.BoxCollider2D","UnityEngine.CircleCollider2D","UnityEngine.SphereCollider","UnityEngine.CapsuleCollider",
            "UnityEngine.Component","UnityEngine.GameObject","UnityEngine.Object","UnityEngine.Renderer","UnityEngine.SpriteRenderer","UnityEngine.Animator",
            "UnityEngine.AudioSource","UnityEngine.Camera","UnityEngine.Screen","UnityEngine.UI.Text","UnityEngine.UI.Image","UnityEngine.UI.Graphic",
            "TMPro.TMP_Text","TMPro.TextMeshProUGUI","TMPro.TextMeshPro","System.Math","System.String","System.Int32","System.Single","System.Boolean","System.Object"
        };
        // Members of otherwise safe types that can run scripts synchronously (OnEnable, Awake,
        // OnTransformParentChanged, messages, coroutines, animation events, physics callbacks)
        // or destroy objects. Any member with one of these names stays an unknown effect.
        static readonly HashSet<string> BlockedMembers=new HashSet<string>(StringComparer.Ordinal)
        {
            "SetActive","enabled","AddComponent","Instantiate","Destroy","DestroyImmediate","DontDestroyOnLoad","SendMessage","SendMessageUpwards",
            "BroadcastMessage","Invoke","InvokeRepeating","CancelInvoke","StartCoroutine","StopCoroutine","StopAllCoroutines","parent","SetParent",
            "SetSiblingIndex","SetAsFirstSibling","SetAsLastSibling","DetachChildren","Simulate","Update","Rebind"
        };

        static ConstantValue Constant(object value)
        {
            if(value==null)return ConstantValue.Null();
            if(value is float f)return ConstantValue.Number(f);
            if(value is int i)return ConstantValue.Int(i);
            if(value is bool b)return ConstantValue.Bool(b);
            if(value is string s)return ConstantValue.Text(s);
            return null;
        }
        static void Operation(Node n,string op,ValueOutput output,params ValueInput[] inputs)
        {n.valueOperation=op;n.valueOutput=output.key;n.operationInputs.AddRange(inputs.Select(p=>p.key));}
        static bool Operation(IUnit unit,Node n,string op,string output,params string[] inputs)
        {
            // Generic units are read by port key (keys equal the C# property names of the stock units).
            if(!unit.valueOutputs.Any(p=>p.key==output) || inputs.Any(k=>!unit.valueInputs.Any(p=>p.key==k)))return false;
            n.valueOperation=op;n.valueOutput=output;n.operationInputs.AddRange(inputs);n.genericOperation=true;return true;
        }
        static string Target(ValueInput input,string assetPath)
        {
            if(!input.hasValidConnection && input.unit.defaultValues.TryGetValue(input.key,out var defaultTarget))
            {
                if(defaultTarget==null && input.nullMeansSelf)return "self:"+assetPath;
                if(defaultTarget is GameObject target && target!=null)return "instance:"+target.GetEntityId();
            }
            if(input.hasValidConnection && input.connection.source.unit is Literal literal && literal.value is GameObject obj && obj!=null)
                return "instance:"+obj.GetEntityId();
            return null;
        }
        static string TypeName(IUnit unit){return unit.GetType().FullName;}
        static bool PureMathUnit(IUnit unit)
        {
            for(var t=unit.GetType();t!=null;t=t.BaseType)
                if(t.IsGenericType)
                {
                    var d=t.GetGenericTypeDefinition();
                    if(d.Namespace=="Unity.VisualScripting" && PureMath.Contains(d.Name))return true;
                }
            return false;
        }
        // An Object-scope variable unit refers to the graph's own GameObject when its object
        // input is unconnected with a null default (null means self) or is connected to This.
        public static bool ObjectSelf(UnifiedVariableUnit unit)
        {
            var input=unit.valueInputs.FirstOrDefault(p=>p.key=="object");
            if(input==null)return false;
            if(input.hasValidConnection)return input.connection.source.unit!=null && TypeName(input.connection.source.unit)==VS+"This";
            return !unit.defaultValues.TryGetValue(input.key,out var value) || value==null || (value is UnityEngine.Object o && o==null);
        }
        public static bool SafeMember(MemberUnit unit)
        {
            try
            {
                var info=unit.member;if(info==null || info.declaringType==null)return false;
                var owner=info.declaringType;var name=info.name;
                if(BlockedMembers.Contains(name))return false;
                if(owner.IsEnum)return true;
                const BindingFlags all=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
                // Plain C# fields never run code on read or write.
                if(!(unit is InvokeMember) && owner.GetField(name,all)!=null)return true;
                return SafeTypes.Contains(owner.FullName);
            }
            catch(Exception){return false;}
        }
        // A unit is safe for variable-effect analysis when it cannot change or observe tracked
        // variables in a way the model does not represent. Unsafe units are LOCAL barriers:
        // SG008 does not search through them and SG009 does not prove an overwrite across them.
        public static bool SafeForVariables(IUnit unit)
        {
            if(unit is UnifiedVariableUnit variable)
            {
                if(variable.kind!=VariableKind.Object)return true; // Graph/Flow tracked; Scene/Application/Saved are separate storage.
                return ObjectSelf(variable);                       // Another object's variables may alias self.
            }
            if(unit is MemberUnit member)return SafeMember(member);
            return unit is SubgraphUnit || unit is GraphInput || unit is GraphOutput || unit is IEventUnit || unit is If || unit is NullCheck || unit is Null || unit is Literal
                || unit is ScalarSum || unit is ScalarSubtract || unit is ScalarMultiply || unit is ScalarDivide || unit is ScalarModulo
                || unit is Negate || unit is And || unit is Or || unit is BinaryComparisonUnit || unit is LoopUnit
                || PureUnits.Contains(TypeName(unit)) || PureMathUnit(unit);
        }
        public static void Read(IUnit unit,Node n,GraphModel model)
        {
            foreach(var p in unit.valueInputs)
                if(!p.hasValidConnection && unit.defaultValues.TryGetValue(p.key,out var value))
                {var c=Constant(value);if(c!=null)n.inputValues.Add(new InputValue{port=p.key,value=c});}
            n.lazyOutputs.AddRange(unit.valueOutputs.Where(p=>p.supportsFetch).Select(p=>p.key));
            if(unit is Literal literal){n.valueOperation="literal";n.valueOutput=literal.output.key;n.literalValue=Constant(literal.value);}
            if(unit is Null nil){n.valueOperation="literal";n.valueOutput=nil.@null.key;n.literalValue=ConstantValue.Null();}
            if(unit is ScalarSubtract sub)Operation(n,"subtract",sub.difference,sub.minuend,sub.subtrahend);
            if(unit is ScalarMultiply mul)Operation(n,"multiply",mul.product,mul.a,mul.b);
            if(unit is ScalarDivide div)Operation(n,"divide",div.quotient,div.dividend,div.divisor);
            if(unit is ScalarModulo mod)Operation(n,"modulo",mod.remainder,mod.dividend,mod.divisor);
            if(unit is ScalarSum sum)
            {
                if(sum.multiInputs.Count==2)Operation(n,"add",sum.sum,sum.multiInputs.ToArray());
                else model.semanticNotes.Add("Constant propagation skips Add with more than two inputs.");
            }
            switch(TypeName(unit))
            {
                case VS+"GenericSum":
                    var keys=unit.valueInputs.Select(p=>p.key).ToArray();
                    if(keys.Length==2)Operation(unit,n,"add","sum",keys);
                    else model.semanticNotes.Add("Constant propagation skips Generic Add with more than two inputs.");
                    break;
                case VS+"GenericSubtract":Operation(unit,n,"subtract","difference","minuend","subtrahend");break;
                case VS+"GenericMultiply":Operation(unit,n,"multiply","product","a","b");break;
                case VS+"GenericDivide":Operation(unit,n,"divide","quotient","dividend","divisor");break;
                case VS+"GenericModulo":Operation(unit,n,"modulo","remainder","dividend","divisor");break;
            }
            if(unit is Negate not)Operation(n,"not",not.output,not.input);
            if(unit is And conjunction)Operation(n,"and",conjunction.result,conjunction.a,conjunction.b);
            if(unit is Or disjunction)Operation(n,"or",disjunction.result,disjunction.a,disjunction.b);
            if(unit is BinaryComparisonUnit comparison)
            {
                bool equal=unit is Equal, notEqual=unit is NotEqual;
                string operation=unit is Less?"less":unit is Greater?"greater":unit is LessOrEqual?"lessEqual":unit is GreaterOrEqual?"greaterEqual":null;
                if(equal||notEqual)operation=comparison.numeric?(equal?"approxEqual":"approxNotEqual"):(equal?"equal":"notEqual");
                if(operation!=null)
                {
                    Operation(n,operation,comparison.comparison,comparison.a,comparison.b);
                    // Non-numeric comparisons use OperatorUtility: integers keep integer semantics.
                    n.genericOperation=!comparison.numeric;
                }
                else model.semanticNotes.Add("Constant propagation skips comparison "+unit.GetType().Name+" at "+n.id+".");
            }
            if(unit is If branch){n.branchCondition=branch.condition.key;n.trueOutput=branch.ifTrue.key;n.falseOutput=branch.ifFalse.key;}
            if(unit is NullCheck check){n.guardInput=check.input.key;n.guardNotNullOutput=check.ifNotNull.key;}
            n.frameEvent=unit is Update || unit is FixedUpdate || unit is LateUpdate;
            if(unit is LoopUnit loop){n.loop=true;n.loopBody=loop.body.key;}
            if(unit is CustomEvent listener){n.eventRole="listener";n.eventNamePort=listener.name.key;n.eventArgumentCount=listener.argumentCount;n.eventTarget=Target(listener.target,model.assetPath);}
            if(unit is TriggerCustomEvent trigger){n.eventRole="trigger";n.eventNamePort=trigger.name.key;n.eventArgumentCount=trigger.argumentCount;n.eventTarget=Target(trigger.target,model.assetPath);}
            if(n.eventRole!=null && n.eventTarget==null)model.semanticNotes.Add("Custom Event target is dynamic at "+n.id+"; matching is unknown.");
            n.unknownEffects=!SafeForVariables(unit);
            if(unit is MemberUnit member && member.member!=null)
            {
                var info=member.member;string owner=info.declaringType?.FullName;string name=info.name;
                n.memberName=owner+"."+name;
                if(info.requiresTarget && member.target!=null){n.dereferenceInput=member.target.key;n.nullMeansSelf=member.target.nullMeansSelf;}
                if(unit is GetMember getter)n.valueOutput=getter.value.key;
                if(unit is InvokeMember invoke && invoke.result!=null)
                {
                    n.valueOutput=invoke.result.key;
                    bool find=(owner=="UnityEngine.GameObject" && (name=="Find"||name=="FindWithTag"||name=="FindGameObjectWithTag"))
                        || (owner=="UnityEngine.Object" && (name=="FindObjectOfType"||name=="FindFirstObjectByType"||name=="FindAnyObjectByType"));
                    bool component=(owner=="UnityEngine.GameObject"||owner=="UnityEngine.Component")
                        && (name=="GetComponent"||name=="GetComponentInChildren"||name=="GetComponentInParent");
                    if(find||component)n.nullableOutput=invoke.result.key;
                    if(find || component || (owner=="UnityEngine.GameObject" && name=="FindGameObjectsWithTag")
                        || (owner=="UnityEngine.Object" && (name=="FindObjectsOfType"||name=="FindObjectsByType"||name=="Instantiate")))
                        n.expensiveReason="Repeated "+n.memberName+" lookup/allocation in a frequently executed context. Consider caching or moving it only if the result remains valid.";
                }
            }
        }
    }
}
