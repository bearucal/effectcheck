// Assets/Editor/AnimatorToJsonWindow.cs
// AnimatorController → JSON(v1.0.0) Exporter (표준 고정 템플릿 최적화)
// - schemaVersion/meta/extensions 헤더 포함
// - Parameters / Layers / States(좌표) / Motions(Clip/BlendTree) / Transitions(Entry/Any/State/Exit)
// - 고정 슬롯: Motion.ref / Motion.blendTree 키 항상 포함(타입 무관)
// - 정렬 규칙: parameters.name, states.name, transitions(from→to→조건수→duration)
// - BlendTree: 1D(Simple1D) / 2D(Freeform/Cartesian) → 평탄화된 children 목록

#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public sealed class AnimatorToJsonWindow : EditorWindow
{
    // =====================[ JSON v1 Schema ]=====================
    [Serializable] public class MetaSpec { public string generatedBy = "AnimatorToJSON"; public string generatedAt = ""; public string notes = ""; }

    [Serializable] public class RefSpec { public string guid = ""; public string path = ""; }

    [Serializable]
    public class ChildMotion1D { public float threshold = 0f; public RefSpec @ref = new RefSpec(); }

    [Serializable]
    public class ChildMotion2D { public float posX = 0f; public float posY = 0f; public RefSpec @ref = new RefSpec(); }

    [Serializable]
    public class BlendTreeSpec
    {
        public string treeType = "1D"; // "1D"|"2D"
        public string blendParameter = "";   // 1D
        public string blendParameterX = "";  // 2D
        public string blendParameterY = "";  // 2D
        public List<ChildMotion1D> children = new List<ChildMotion1D>();   // 1D
        public List<ChildMotion2D> children2D = new List<ChildMotion2D>(); // 2D
    }

    [Serializable]
    public class MotionSpec
    {
        public string type = "Clip"; // "Clip"|"BlendTree"
        public RefSpec @ref = new RefSpec();         // 항상 존재(빈값 가능)
        public BlendTreeSpec blendTree = null;       // 항상 키 존재: JSON 직렬화 시 null 허용
    }

    [Serializable]
    public class StateSpec
    {
        public string name = "";
        public MotionSpec motion = new MotionSpec();
        public float speed = 1f;
        public string tag = "";
        public bool writeDefaultValues = true;
        public bool mirror = false;

        // 고정 템플릿: 항상 true + 좌표 기록
        public bool useCustomPosition = true;
        public float posX = 0f;
        public float posY = 0f;
    }

    [Serializable]
    public class ConditionSpec
    {
        public string parameter = "";
        public string mode = "If"; // "If","IfNot","Greater","Less","Equals","NotEqual"
        public float threshold = 0f;
    }

    [Serializable]
    public class TransitionSpec
    {
        public string from = ""; // Entry는 "", AnyState는 "AnyState"로 고정 슬롯 유지
        public string to = "";   // 상태명 또는 "Exit"(Entry에는 상태명만 의미)
        public bool hasExitTime = false;
        public bool fixedDuration = true;
        public float duration = 0.1f;
        public float exitTime = 0f;
        public float offset = 0f;
        public List<ConditionSpec> conditions = new List<ConditionSpec>();
    }

    [Serializable]
    public class ParameterSpec
    {
        public string name = "";
        public string type = "Float"; // "Float","Int","Bool","Trigger"
        public float defaultFloat = 0f;
        public int defaultInt = 0;
        public bool defaultBool = false;
    }

    [Serializable]
    public class AutoLayoutSpec
    {
        public bool enabled = true;
        public float originX = -500f;
        public float originY = -100f;
        public float xStep = 240f;
        public float yStep = 140f;
        public int columns = 4;
        public string groupBy = "prefix+stance"; // "none"|"prefix"|"stance"|"prefix+stance"
        public bool placeHubs = true;
    }

    [Serializable]
    public class LayerSpec
    {
        public string name = "Base Layer";
        public float defaultWeight = 1f;
        public List<StateSpec> states = new List<StateSpec>();
        public List<TransitionSpec> transitions = new List<TransitionSpec>();         // from → to (Exit 허용)
        public List<TransitionSpec> anyStateTransitions = new List<TransitionSpec>(); // "from":"AnyState"
        public List<TransitionSpec> entryTransitions = new List<TransitionSpec>();    // "from":""
        public AutoLayoutSpec autoLayout = new AutoLayoutSpec();
    }

    [Serializable]
    public class AnimatorSpec
    {
        // v1 헤더
        public string schemaVersion = "1.0.0";
        public MetaSpec meta = new MetaSpec();

        public string controllerName = "Animator";
        public string savePath = "Assets/Animator.controller";
        public List<ParameterSpec> parameters = new List<ParameterSpec>();
        public List<LayerSpec> layers = new List<LayerSpec>();

        // 확장 슬롯(라운드트립 호환; Import에서 무시)
        public Dictionary<string, object> extensions = new Dictionary<string, object>();
    }
    // ============================================================

    // ---------- UI ----------
    private AnimatorController _controller;
    private bool _prettyJson = true;
    private bool _applySorting = true;

    [MenuItem("Tools/Animator/Export To JSON (v1)")]
    public static void Open()
    {
        var win = GetWindow<AnimatorToJsonWindow>("Animator To JSON (v1)");
        win.minSize = new Vector2(460, 160);
        win.Show();
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Animator → JSON Exporter (v1.0.0)", EditorStyles.boldLabel);
        _controller = (AnimatorController)EditorGUILayout.ObjectField("Animator Controller", _controller, typeof(AnimatorController), false);

        if (_controller == null && Selection.activeObject is AnimatorController sel)
            _controller = sel;

        _prettyJson = EditorGUILayout.ToggleLeft("Pretty print JSON", _prettyJson);
        _applySorting = EditorGUILayout.ToggleLeft("Apply sorting (diff 안정화)", _applySorting);

        using (new EditorGUI.DisabledScope(_controller == null))
        {
            if (GUILayout.Button("Export Selected Animator To JSON"))
                ExportSelected();
        }

        EditorGUILayout.HelpBox(
            "표준 고정 템플릿(v1)으로 내보냅니다.\n" +
            "- schemaVersion/meta/extensions 포함\n" +
            "- parameters/states/transitions 정렬(선택)\n" +
            "- 모든 상태 좌표(useCustomPosition=true) 기록\n" +
            "- Motion.ref / Motion.blendTree 키 항상 존재(타입 무관)", MessageType.Info);
    }

    private void ExportSelected()
    {
        if (_controller == null)
        {
            EditorUtility.DisplayDialog("Animator To JSON", "Animator Controller를 선택하세요.", "OK");
            return;
        }

        var spec = BuildSpec(_controller);
        if (_applySorting) ApplySorting(spec);

        string json = JsonUtility.ToJson(spec, _prettyJson);

        string suggested = $"{_controller.name}.json";
        string dir = Application.dataPath;
        string path = EditorUtility.SaveFilePanel("Save Animator JSON (v1)", dir, suggested, "json");
        if (!string.IsNullOrEmpty(path))
        {
            File.WriteAllText(path, json);
            EditorUtility.RevealInFinder(path);
            Debug.Log($"[AnimatorToJSON] Saved: {path}");
        }
    }

    // ---------- Build Spec ----------
    private AnimatorSpec BuildSpec(AnimatorController ctrl)
    {
        var spec = new AnimatorSpec
        {
            controllerName = ctrl.name,
            savePath = AssetDatabase.GetAssetPath(ctrl),
        };
        spec.meta.generatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");

        // Parameters
        foreach (var p in ctrl.parameters)
        {
            spec.parameters.Add(new ParameterSpec
            {
                name = p.name,
                type = p.type.ToString(), // Float/Int/Bool/Trigger
                defaultFloat = p.defaultFloat,
                defaultInt = p.defaultInt,
                defaultBool = p.defaultBool
            });
        }

        // Layers
        foreach (var layer in ctrl.layers)
            spec.layers.Add(ExportLayer(layer));

        return spec;
    }

    private LayerSpec ExportLayer(AnimatorControllerLayer layer)
    {
        var ls = new LayerSpec
        {
            name = layer.name,
            defaultWeight = layer.defaultWeight,
            autoLayout = new AutoLayoutSpec() // 기본값만 기록(Import 참고용)
        };

        var sm = layer.stateMachine;

        // States (최상위 State만)
        foreach (var child in sm.states)
        {
            var st = child.state;
            var s = new StateSpec
            {
                name = st.name,
                speed = st.speed,
                tag = st.tag,
                writeDefaultValues = st.writeDefaultValues,
                mirror = st.mirror,

                useCustomPosition = true,
                posX = child.position.x,
                posY = child.position.y,

                motion = ExportMotion(st.motion, st.name)
            };
            // 고정 슬롯 보장: Clip인 경우에도 blendTree 키 존재하도록 null 유지
            if (s.motion != null && s.motion.type == "Clip" && s.motion.blendTree == null)
            {
                s.motion.blendTree = null; // 명시적
            }
            // Clip이든 BlendTree든 ref 슬롯은 항상 존재 (ExportMotion에서 보장)
            ls.states.Add(s);
        }

        // Entry transitions (AnimatorTransition)
        foreach (var t in sm.entryTransitions)
        {
            var to = t.destinationState != null ? t.destinationState.name
                     : (t.destinationStateMachine != null ? t.destinationStateMachine.name : null);
            if (string.IsNullOrEmpty(to)) continue;

            ls.entryTransitions.Add(new TransitionSpec
            {
                from = "",         // 고정 슬롯
                to = to,
                // AnimatorTransition은 시간 속성 없음 → 기본값 유지
                conditions = ExportConditions(t.conditions)
            });
        }

        // AnyState transitions (AnimatorStateTransition)
        foreach (var t in sm.anyStateTransitions)
        {
            var to = t.destinationState != null ? t.destinationState.name
                     : (t.destinationStateMachine != null ? t.destinationStateMachine.name : null);
            if (string.IsNullOrEmpty(to)) continue;

            var ts = ExportStateTransition("AnyState", to, t);
            ls.anyStateTransitions.Add(ts);
        }

        // Normal transitions for each state
        foreach (var child in sm.states)
        {
            var fromState = child.state;
            foreach (var t in fromState.transitions)
            {
                if (t.isExit)
                {
                    ls.transitions.Add(ExportStateTransition(fromState.name, "Exit", t));
                    continue;
                }

                var to = t.destinationState != null ? t.destinationState.name
                         : (t.destinationStateMachine != null ? t.destinationStateMachine.name : null);
                if (!string.IsNullOrEmpty(to))
                    ls.transitions.Add(ExportStateTransition(fromState.name, to, t));
            }
        }

        return ls;
    }

    private TransitionSpec ExportStateTransition(string from, string to, AnimatorStateTransition t)
    {
        return new TransitionSpec
        {
            from = from ?? "",
            to = to ?? "",
            hasExitTime = t.hasExitTime,
            fixedDuration = t.hasFixedDuration,
            duration = t.duration,
            exitTime = t.exitTime,
            offset = t.offset,
            conditions = ExportConditions(t.conditions)
        };
    }

    private List<ConditionSpec> ExportConditions(AnimatorCondition[] conds)
    {
        var list = new List<ConditionSpec>();
        if (conds == null) return list;

        foreach (var c in conds)
        {
            list.Add(new ConditionSpec
            {
                parameter = c.parameter,
                mode = c.mode.ToString(), // If/IfNot/Greater/Less/Equals/NotEqual
                threshold = c.threshold
            });
        }
        return list;
    }

    // ---------- Motion / BlendTree ----------
    private MotionSpec ExportMotion(Motion m, string ownerStateName)
    {
        if (m == null) return new MotionSpec { type = "Clip", @ref = new RefSpec(), blendTree = null };

        var ms = new MotionSpec();

        if (m is AnimationClip clip)
        {
            ms.type = "Clip";
            ms.@ref = MakeRefSpec(clip);   // ref 슬롯 항상 제공
            ms.blendTree = null;           // 고정 슬롯 유지(키 존재)
            return ms;
        }

        if (m is BlendTree tree)
        {
            ms.type = "BlendTree";
            ms.@ref = new RefSpec();       // 키 유지(빈값)
            ms.blendTree = ExportBlendTree(tree);
            return ms;
        }

        // 기타 타입은 빈 ref + null blendTree로
        ms.type = "Clip";
        ms.@ref = new RefSpec();
        ms.blendTree = null;
        return ms;
    }

    private RefSpec MakeRefSpec(AnimationClip clip)
    {
        var path = AssetDatabase.GetAssetPath(clip);
        var guid = string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path);
        return new RefSpec { guid = guid ?? "", path = path ?? "" };
    }

    private BlendTreeSpec ExportBlendTree(BlendTree tree)
    {
        var spec = new BlendTreeSpec();

        // 1D vs 2D 판정
        if (tree.blendType == BlendTreeType.Simple1D)
        {
            spec.treeType = "1D";
            spec.blendParameter = tree.blendParameter;
            spec.children = new List<ChildMotion1D>();

            foreach (var ch in FlattenChildren(tree))
            {
                var clip = ch.motion as AnimationClip;
                if (clip == null) continue;
                spec.children.Add(new ChildMotion1D
                {
                    threshold = ch.threshold,
                    @ref = MakeRefSpec(clip)
                });
            }
            // 2D 슬롯은 비워둠
            spec.children2D = new List<ChildMotion2D>();
        }
        else
        {
            spec.treeType = "2D";
            spec.blendParameterX = tree.blendParameter;
            spec.blendParameterY = tree.blendParameterY;
            spec.children2D = new List<ChildMotion2D>();

            foreach (var ch in FlattenChildren(tree))
            {
                var clip = ch.motion as AnimationClip;
                if (clip == null) continue;
                spec.children2D.Add(new ChildMotion2D
                {
                    posX = ch.position.x,
                    posY = ch.position.y,
                    @ref = MakeRefSpec(clip)
                });
            }
            // 1D 슬롯은 비워둠
            spec.children = new List<ChildMotion1D>();
        }

        return spec;
    }

    // BlendTree 중첩을 재귀로 평탄화하여 최종 Clip child 목록을 반환
    private IEnumerable<ChildMotion> FlattenChildren(BlendTree root)
    {
        var stack = new Stack<(BlendTree tree, float parentTimeScale)>();
        stack.Push((root, 1f));

        while (stack.Count > 0)
        {
            var (tree, parentScale) = stack.Pop();
            if (tree == null) continue;

            foreach (var ch in tree.children)
            {
                if (ch.motion is AnimationClip)
                {
                    yield return ch; // timeScale/weight 정보는 스키마 미사용
                }
                else if (ch.motion is BlendTree bt)
                {
                    stack.Push((bt, parentScale * ch.timeScale));
                }
            }
        }
    }

    // ---------- Sorting (Diff 안정화) ----------
    private void ApplySorting(AnimatorSpec spec)
    {
        if (spec.parameters != null)
            spec.parameters = spec.parameters.OrderBy(p => p?.name, StringComparer.Ordinal).ToList();

        if (spec.layers == null) return;
        foreach (var layer in spec.layers)
        {
            if (layer == null) continue;

            if (layer.states != null)
                layer.states = layer.states.OrderBy(s => s?.name, StringComparer.Ordinal).ToList();

            if (layer.entryTransitions != null)
                layer.entryTransitions = SortTransitions(layer.entryTransitions);

            if (layer.anyStateTransitions != null)
                layer.anyStateTransitions = SortTransitions(layer.anyStateTransitions);

            if (layer.transitions != null)
                layer.transitions = SortTransitions(layer.transitions);
        }
    }

    private List<TransitionSpec> SortTransitions(List<TransitionSpec> list)
    {
        return list
            .OrderBy(t => t?.from ?? "", StringComparer.Ordinal)
            .ThenBy(t => t?.to ?? "", StringComparer.Ordinal)
            .ThenBy(t => t?.conditions?.Count ?? 0)
            .ThenBy(t => t?.duration ?? 0f)
            .ToList();
    }
}
#endif
