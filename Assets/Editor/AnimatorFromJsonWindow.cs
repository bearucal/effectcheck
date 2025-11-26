// AnimatorFromJsonWindow.cs (v1 template–optimized)
// JSON(v1.0.0) → AnimatorController 생성/갱신 툴
// - 스키마 헤더(schemaVersion/meta) 지원
// - Import 전 사전 검증 & 정렬 규칙 적용
// - 파라미터/레이어/상태/전이/AnyState/Entry/BlendTree(1D/2D) 지원
// - GUID 또는 Path로 AnimationClip 로드
// - 상태는 "처음부터 좌표로 생성"
// - savePath 상위 폴더 자동 생성

#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public sealed class AnimatorFromJsonWindow : EditorWindow
{
    // =====================[ JSON v1 Schema ]=====================
    [Serializable] public class MetaSpec { public string generatedBy; public string generatedAt; public string notes; }

    [Serializable] public class RefSpec { public string guid; public string path; }

    [Serializable]
    public class MotionSpec
    {
        public string type; // "Clip" | "BlendTree"
        public RefSpec @ref; // 항상 존재(빈값 가능)
        public BlendTreeSpec blendTree; // 항상 존재(1D/2D 또는 null)
    }

    [Serializable]
    public class StateSpec
    {
        public string name;
        public MotionSpec motion;
        public float speed = 1f;
        public string tag = "";
        public bool writeDefaultValues = true;
        public bool mirror = false;

        // 고정 템플릿: 항상 존재, 기본은 true+0,0
        public bool useCustomPosition = true;
        public float posX = 0f;
        public float posY = 0f;
    }

    [Serializable]
    public class ConditionSpec
    {
        public string parameter;
        public string mode; // "If","IfNot","Greater","Less","Equals","NotEqual"
        public float threshold;
    }

    [Serializable]
    public class TransitionSpec
    {
        public string from; // 일반 전이에서 사용. Any/Entry는 무시됨
        public string to;   // 상태명 또는 "Exit" (Entry에는 상태명만 허용)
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
        public string name;
        public string type; // "Float","Int","Bool","Trigger"
        public float defaultFloat;
        public int defaultInt;
        public bool defaultBool;
    }

    [Serializable] public class ChildMotion1D { public float threshold; public RefSpec @ref; }
    [Serializable] public class ChildMotion2D { public float posX; public float posY; public RefSpec @ref; }

    [Serializable]
    public class BlendTreeSpec
    {
        public string treeType; // "1D"|"2D"
        public string blendParameter;   // 1D
        public string blendParameterX;  // 2D
        public string blendParameterY;  // 2D
        public List<ChildMotion1D> children = new List<ChildMotion1D>();   // 1D
        public List<ChildMotion2D> children2D = new List<ChildMotion2D>(); // 2D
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
        public List<TransitionSpec> transitions = new List<TransitionSpec>();
        public List<TransitionSpec> anyStateTransitions = new List<TransitionSpec>();
        public List<TransitionSpec> entryTransitions = new List<TransitionSpec>();
        public AutoLayoutSpec autoLayout = new AutoLayoutSpec();
    }

    [Serializable]
    public class AnimatorSpec
    {
        // v1 header
        public string schemaVersion = "1.0.0";
        public MetaSpec meta = new MetaSpec() { generatedBy = "", generatedAt = "", notes = "" };

        public string controllerName = "Animator";
        public string savePath = "Assets/Animator.controller";
        public List<ParameterSpec> parameters = new List<ParameterSpec>();
        public List<LayerSpec> layers = new List<LayerSpec>();

        // 확장 슬롯(무시)
        public Dictionary<string, object> extensions = new Dictionary<string, object>();
    }
    // ============================================================

    private TextAsset _jsonAsset;
    private bool _strictMode = true;   // 알 수 없는/잘못된 값에 엄격
    private bool _verboseLog = true;   // 상세 로그
    private Vector2 _scroll;

    // ---------- UI ----------
    [MenuItem("Tools/Animator/Build From JSON (v1)")]
    public static void Open()
    {
        var win = GetWindow<AnimatorFromJsonWindow>("Animator From JSON (v1)");
        win.minSize = new Vector2(420, 250);
        win.Show();
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Animator From JSON (v1.0.0)", EditorStyles.boldLabel);
        _jsonAsset = (TextAsset)EditorGUILayout.ObjectField("JSON", _jsonAsset, typeof(TextAsset), false);

        _strictMode = EditorGUILayout.ToggleLeft("Strict mode (invalid schema fails import)", _strictMode);
        _verboseLog = EditorGUILayout.ToggleLeft("Verbose log", _verboseLog);

        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(_jsonAsset == null))
        {
            if (GUILayout.Button("Validate Only"))
            {
                ValidateOnly();
            }
            if (GUILayout.Button("Build / Update Animator"))
            {
                BuildClicked();
            }
        }

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "v1 고정 템플릿 지원:\n- schemaVersion/meta 헤더\n- 정렬 규칙 적용(parameters/states/transitions)\n- 참조/클립 사전 검증 + Strict 모드",
            MessageType.Info
        );
    }

    private void ValidateOnly()
    {
        if (_jsonAsset == null) return;
        var json = _jsonAsset.text;
        if (TryParse(json, out var spec))
        {
            var report = ValidateSpec(spec, _strictMode);
            if (report.Errors.Count == 0)
                Debug.Log("[AnimatorFromJSON] Validation OK");
            else
                Debug.LogError($"[AnimatorFromJSON] Validation Failed:\n{string.Join("\n", report.Errors)}");
        }
    }

    private void BuildClicked()
    {
        if (_jsonAsset == null)
        {
            ShowNotification(new GUIContent("JSON 파일을 지정하세요."));
            return;
        }
        BuildOrUpdateAnimator(_jsonAsset.text);
    }

    // ---------- Parse ----------
    private bool TryParse(string json, out AnimatorSpec spec)
    {
        try
        {
            spec = JsonUtility.FromJson<AnimatorSpec>(json);
        }
        catch (Exception e)
        {
            Debug.LogError("JSON 파싱 실패: " + e);
            spec = null;
            return false;
        }

        if (spec == null)
        {
            Debug.LogError("AnimatorSpec 비어있음.");
            return false;
        }
        return true;
    }

    // ---------- Build ----------
    private void BuildOrUpdateAnimator(string json)
    {
        if (!TryParse(json, out var spec)) return;

        // 1) 헤더 확인
        if (string.IsNullOrEmpty(spec.schemaVersion))
        {
            if (_strictMode)
            {
                Debug.LogError("[AnimatorFromJSON] schemaVersion 누락");
                return;
            }
            else
            {
                spec.schemaVersion = "1.0.0";
            }
        }
        if (spec.schemaVersion != "1.0.0")
        {
            Debug.LogError($"[AnimatorFromJSON] 지원하지 않는 schemaVersion: {spec.schemaVersion}");
            return;
        }

        // 2) 정렬 규칙 적용
        ApplySorting(spec);

        // 3) 사전 검증
        var report = ValidateSpec(spec, _strictMode);
        if (report.Errors.Count > 0)
        {
            Debug.LogError($"[AnimatorFromJSON] Validation Failed:\n{string.Join("\n", report.Errors)}");
            return;
        }
        if (_verboseLog && report.Warnings.Count > 0)
            Debug.LogWarning("[AnimatorFromJSON] Validation Warnings:\n" + string.Join("\n", report.Warnings));

        // 4) 저장 경로 준비
        string savePath = string.IsNullOrEmpty(spec.savePath)
            ? ("Assets/" + spec.controllerName + ".controller")
            : spec.savePath.Replace('\\', '/');

        try { EnsureAssetFolderExists(savePath); }
        catch (Exception e)
        {
            Debug.LogError("[AnimatorFromJSON] 경로 생성 실패: " + e);
            return;
        }

        // 5) 컨트롤러 로드/생성
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(savePath);
        if (controller == null)
        {
            controller = AnimatorController.CreateAnimatorControllerAtPath(savePath);
            controller.name = spec.controllerName;
            if (_verboseLog) Debug.Log($"[AnimatorFromJSON] 새 컨트롤러 생성: {savePath}");
        }
        else
        {
            controller.name = spec.controllerName;
            if (_verboseLog) Debug.Log($"[AnimatorFromJSON] 기존 컨트롤러 갱신: {savePath}");
        }

        // 6) 파라미터/레이어 반영
        EnsureParameters(controller, spec.parameters);
        EnsureLayers(controller, spec.layers);

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[AnimatorFromJSON] 완료");
    }

    private static void EnsureAssetFolderExists(string assetPath)
    {
        string normalized = assetPath.Replace('\\', '/');
        if (!normalized.StartsWith("Assets/") && normalized != "Assets")
            throw new Exception($"savePath must start with 'Assets': {assetPath}");

        string dir = Path.GetDirectoryName(normalized)?.Replace('\\', '/');
        if (string.IsNullOrEmpty(dir) || dir == "Assets") return;

        string[] parts = dir.Split('/');
        string cur = parts[0]; // "Assets"
        for (int i = 1; i < parts.Length; i++)
        {
            string next = cur + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(cur, parts[i]);
            cur = next;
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

    // ---------- Validation ----------
    private sealed class ValidationReport
    {
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
    }

    private ValidationReport ValidateSpec(AnimatorSpec spec, bool strict)
    {
        var rep = new ValidationReport();

        // controllerName/savePath
        if (string.IsNullOrEmpty(spec.controllerName))
            rep.Errors.Add("controllerName 필수");
        if (string.IsNullOrEmpty(spec.savePath))
            rep.Warnings.Add("savePath가 비어있습니다(기본 경로 사용).");

        // parameters
        var paramNames = new HashSet<string>(StringComparer.Ordinal);
        if (spec.parameters != null)
        {
            foreach (var p in spec.parameters)
            {
                if (p == null || string.IsNullOrEmpty(p.name))
                {
                    rep.Errors.Add("parameters에 빈 name 발견");
                    continue;
                }
                if (!paramNames.Add(p.name))
                    rep.Errors.Add($"parameters 중복: {p.name}");
                if (!IsValidParamType(p.type))
                {
                    if (strict) rep.Errors.Add($"알 수 없는 Parameter.type: {p.type} ({p.name})");
                    else rep.Warnings.Add($"비권장 Parameter.type: {p.type} ({p.name})");
                }
            }
        }

        // layers
        if (spec.layers == null || spec.layers.Count == 0)
            rep.Warnings.Add("layers가 비어있습니다.");

        foreach (var layer in spec.layers ?? new List<LayerSpec>())
        {
            if (layer == null)
            {
                rep.Errors.Add("layers 항목이 null");
                continue;
            }

            // states
            var stateNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in layer.states ?? new List<StateSpec>())
            {
                if (s == null || string.IsNullOrEmpty(s.name))
                {
                    rep.Errors.Add($"layer '{layer.name}'에 이름 없는 state");
                    continue;
                }
                if (!stateNames.Add(s.name))
                    rep.Errors.Add($"layer '{layer.name}' 상태명 중복: {s.name}");

                // motion
                if (s.motion == null)
                {
                    rep.Errors.Add($"state '{s.name}' motion 누락");
                    continue;
                }
                if (!IsValidMotionType(s.motion.type))
                {
                    if (strict) rep.Errors.Add($"state '{s.name}' 알 수 없는 motion.type: {s.motion.type}");
                    else rep.Warnings.Add($"state '{s.name}' 비권장 motion.type: {s.motion.type}");
                }

                // 좌표 (고정 템플릿: useCustomPosition true 권장)
                if (!s.useCustomPosition)
                    rep.Warnings.Add($"state '{s.name}' useCustomPosition=false (좌표 생성은 가능하지만 권장 템플릿과 다름)");
            }

            // entryTransitions: to는 상태명만 허용
            foreach (var t in layer.entryTransitions ?? new List<TransitionSpec>())
            {
                if (string.IsNullOrEmpty(t?.to))
                {
                    rep.Errors.Add($"layer '{layer.name}' entryTransitions에 to 누락");
                    continue;
                }
                if (string.Equals(t.to, "Exit", StringComparison.OrdinalIgnoreCase))
                    rep.Errors.Add($"layer '{layer.name}' Entry→Exit 전이는 허용되지 않음");
                if (!stateNames.Contains(t.to))
                    rep.Errors.Add($"layer '{layer.name}' Entry 전이 대상 미존재: {t.to}");
                CheckConditions(t, paramNames, rep, strict, "Entry");
            }

            // anyStateTransitions: to는 상태명
            foreach (var t in layer.anyStateTransitions ?? new List<TransitionSpec>())
            {
                if (string.IsNullOrEmpty(t?.to))
                {
                    rep.Errors.Add($"layer '{layer.name}' AnyState 전이에 to 누락");
                    continue;
                }
                if (string.Equals(t.to, "Exit", StringComparison.OrdinalIgnoreCase))
                    rep.Errors.Add($"layer '{layer.name}' AnyState→Exit 전이는 허용되지 않음");
                if (!stateNames.Contains(t.to))
                    rep.Errors.Add($"layer '{layer.name}' AnyState 전이 대상 미존재: {t.to}");
                CheckConditions(t, paramNames, rep, strict, "AnyState");
            }

            // transitions: from/to (to는 상태 또는 "Exit")
            foreach (var t in layer.transitions ?? new List<TransitionSpec>())
            {
                if (string.IsNullOrEmpty(t?.from) || string.IsNullOrEmpty(t?.to))
                {
                    rep.Errors.Add($"layer '{layer.name}' transitions에 from/to 누락");
                    continue;
                }
                if (!stateNames.Contains(t.from))
                    rep.Errors.Add($"layer '{layer.name}' 전이 from 미존재: {t.from}");
                if (!string.Equals(t.to, "Exit", StringComparison.OrdinalIgnoreCase) && !stateNames.Contains(t.to))
                    rep.Errors.Add($"layer '{layer.name}' 전이 to 대상 미존재: {t.to}");

                CheckConditions(t, paramNames, rep, strict, "StateTransition");
            }
        }

        // Clip 로드 가능성(선택적으로 검사)
        // - guid 또는 path 중 하나라도 제공되어 있으면 시도
        foreach (var layer in spec.layers ?? new List<LayerSpec>())
        {
            foreach (var s in layer.states ?? new List<StateSpec>())
            {
                var m = s.motion;
                if (m == null) continue;

                if (string.Equals(m.type, "Clip", StringComparison.OrdinalIgnoreCase))
                {
                    TestClipLoad(m.@ref, $"state '{s.name}' clip", rep, strict);
                }
                else if (string.Equals(m.type, "BlendTree", StringComparison.OrdinalIgnoreCase))
                {
                    if (m.blendTree == null)
                    {
                        if (strict) rep.Errors.Add($"state '{s.name}' blendTree 누락");
                        else rep.Warnings.Add($"state '{s.name}' blendTree 누락");
                    }
                    else
                    {
                        if (string.Equals(m.blendTree.treeType, "1D", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (var c in m.blendTree.children ?? new List<ChildMotion1D>())
                                TestClipLoad(c.@ref, $"state '{s.name}' 1D child", rep, false);
                        }
                        else if (string.Equals(m.blendTree.treeType, "2D", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (var c in m.blendTree.children2D ?? new List<ChildMotion2D>())
                                TestClipLoad(c.@ref, $"state '{s.name}' 2D child", rep, false);
                        }
                        else
                        {
                            if (strict) rep.Errors.Add($"state '{s.name}' 알 수 없는 BlendTree.treeType: {m.blendTree.treeType}");
                        }
                    }
                }
            }
        }

        return rep;
    }

    private void CheckConditions(TransitionSpec t, HashSet<string> paramNames, ValidationReport rep, bool strict, string ctx)
    {
        foreach (var c in t.conditions ?? new List<ConditionSpec>())
        {
            if (string.IsNullOrEmpty(c?.parameter))
            {
                rep.Errors.Add($"{ctx} 전이에 parameter 누락");
                continue;
            }
            if (!paramNames.Contains(c.parameter))
                rep.Errors.Add($"{ctx} 전이에 미등록 파라미터 참조: {c.parameter}");
            if (!IsValidConditionMode(c.mode))
            {
                if (strict) rep.Errors.Add($"{ctx} 전이에 알 수 없는 mode: {c.mode}");
                else rep.Warnings.Add($"{ctx} 전이에 비권장 mode: {c.mode}");
            }
        }
    }

    private bool TestClipLoad(RefSpec r, string label, ValidationReport rep, bool strict)
    {
        if (r == null) { if (strict) rep.Errors.Add($"{label}: ref 누락"); return false; }

        string path = r.path;
        if (!string.IsNullOrEmpty(r.guid))
        {
            var gp = AssetDatabase.GUIDToAssetPath(r.guid);
            if (!string.IsNullOrEmpty(gp)) path = gp;
        }
        if (string.IsNullOrEmpty(path))
        {
            rep.Warnings.Add($"{label}: guid/path 둘 다 비어있음");
            return false;
        }
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (clip == null)
        {
            rep.Warnings.Add($"{label}: 경로에서 Clip 로드 실패 → {path}");
            return false;
        }
        return true;
    }

    private bool IsValidParamType(string s)
        => s == "Float" || s == "Int" || s == "Bool" || s == "Trigger";

    private bool IsValidMotionType(string s)
        => s == "Clip" || s == "BlendTree";

    private bool IsValidConditionMode(string s)
        => s == "If" || s == "IfNot" || s == "Greater" || s == "Less" || s == "Equals" || s == "NotEqual";

    // ---------- Parameters ----------
    private void EnsureParameters(AnimatorController controller, List<ParameterSpec> parameters)
    {
        if (parameters == null) return;

        // 기존 파라미터를 맵으로
        var existingNames = controller.parameters.Select(p => p.name).ToHashSet(StringComparer.Ordinal);

        foreach (var p in parameters)
        {
            if (p == null || string.IsNullOrEmpty(p.name)) continue;

            var type = ParseParamType(p.type);
            if (!existingNames.Contains(p.name))
            {
                controller.AddParameter(new AnimatorControllerParameter
                {
                    name = p.name,
                    type = type,
                    defaultFloat = p.defaultFloat,
                    defaultInt = p.defaultInt,
                    defaultBool = p.defaultBool
                });
            }
            else
            {
                // 기본값/타입 갱신(삭제 후 재추가)
                int idx = Array.FindIndex(controller.parameters, prm => prm.name == p.name);
                if (idx >= 0) controller.RemoveParameter(idx);
                controller.AddParameter(new AnimatorControllerParameter
                {
                    name = p.name,
                    type = type,
                    defaultFloat = p.defaultFloat,
                    defaultInt = p.defaultInt,
                    defaultBool = p.defaultBool
                });
            }
        }
    }

    private AnimatorControllerParameterType ParseParamType(string s)
    {
        switch (s)
        {
            case "Float": return AnimatorControllerParameterType.Float;
            case "Int": return AnimatorControllerParameterType.Int;
            case "Bool": return AnimatorControllerParameterType.Bool;
            case "Trigger": return AnimatorControllerParameterType.Trigger;
            default: return AnimatorControllerParameterType.Float;
        }
    }

    // ---------- Layers ----------
    private void EnsureLayers(AnimatorController controller, List<LayerSpec> layers)
    {
        if (layers == null) return;

        foreach (var layerSpec in layers)
        {
            var layer = GetOrCreateLayer(controller, layerSpec.name, layerSpec.defaultWeight);

            // 1) 배치 계획 (수동 우선)
            var planned = PlanLayoutPositions(layerSpec);

            // 2) 상태 재구성(좌표 포함)
            RebuildStatesWithPositions(controller, layer, layerSpec.states, planned);

            // 3) 전이 재구성
            ClearAllTransitions(layer);
            EnsureEntryTransitions(layer, layerSpec.entryTransitions);
            EnsureAnyStateTransitions(layer, layerSpec.anyStateTransitions);
            EnsureTransitions(layer, layerSpec.transitions);

            // 4) 기본 상태 지정
            TrySetDefaultStateFromEntry(layer, layerSpec.entryTransitions);

            // 5) 허브 배치
            if (layerSpec.autoLayout != null && layerSpec.autoLayout.enabled)
                PlaceHubs(layer.stateMachine, layerSpec.autoLayout);
        }
    }

    private AnimatorControllerLayer GetOrCreateLayer(AnimatorController controller, string name, float weight)
    {
        for (int i = 0; i < controller.layers.Length; i++)
        {
            if (controller.layers[i].name == name)
            {
                var l = controller.layers[i];
                l.defaultWeight = weight;
                if (l.stateMachine == null)
                {
                    var sm = new AnimatorStateMachine { name = name + "_SM", hideFlags = HideFlags.HideInHierarchy };
                    AssetDatabase.AddObjectToAsset(sm, controller);
                    l.stateMachine = sm;
                }
                controller.layers[i] = l;
                return controller.layers[i];
            }
        }

        var newLayer = new AnimatorControllerLayer
        {
            name = name,
            defaultWeight = weight,
            stateMachine = new AnimatorStateMachine { name = name + "_SM", hideFlags = HideFlags.HideInHierarchy }
        };
        AssetDatabase.AddObjectToAsset(newLayer.stateMachine, controller);
        controller.AddLayer(newLayer);
        return controller.layers.Last();
    }

    // ---------- Layout Planning ----------
    private Dictionary<string, Vector2> PlanLayoutPositions(LayerSpec spec)
    {
        var layout = spec.autoLayout ?? new AutoLayoutSpec();
        var result = new Dictionary<string, Vector2>(StringComparer.Ordinal);

        // 1) 수동 우선
        foreach (var s in spec.states ?? new List<StateSpec>())
        {
            if (s == null || string.IsNullOrEmpty(s.name)) continue;
            if (s.useCustomPosition) result[s.name] = new Vector2(s.posX, s.posY);
        }

        if ((spec.states == null || spec.states.Count == 0) || !layout.enabled)
            return result;

        // 2) 자동 배치
        string Key(string name)
        {
            string prefix = name.Contains("_") ? name.Split('_')[0] : name;
            string stance = (name.IndexOf("Martial", StringComparison.OrdinalIgnoreCase) >= 0) ? "Martial"
                        : (name.IndexOf("Magic", StringComparison.OrdinalIgnoreCase) >= 0) ? "Magic" : "Neutral";
            switch ((layout.groupBy ?? "prefix+stance").ToLowerInvariant())
            {
                case "none": return "All";
                case "prefix": return prefix;
                case "stance": return stance;
                default: return prefix + "|" + stance;
            }
        }

        var toPlace = (spec.states ?? new List<StateSpec>())
            .Where(s => s != null && !string.IsNullOrEmpty(s.name) && !s.useCustomPosition)
            .OrderBy(s => s.name, StringComparer.Ordinal)
            .ToList();

        var groups = toPlace.GroupBy(s => Key(s.name)).OrderBy(g => g.Key, StringComparer.Ordinal);

        float originX = layout.originX;
        float originY = layout.originY;
        float xStep = layout.xStep;
        float yStep = layout.yStep;
        int columns = Math.Max(1, layout.columns);

        float curY = originY;
        foreach (var g in groups)
        {
            int col = 0, row = 0, count = 0;
            foreach (var s in g)
            {
                float x = originX + xStep * col;
                float y = curY - yStep * row;
                result[s.name] = new Vector2(x, y);
                col++; count++;
                if (col >= columns) { col = 0; row++; }
            }
            int rowsUsed = Math.Max(1, (count + columns - 1) / columns);
            curY -= yStep * (rowsUsed + 1);
        }

        return result;
    }

    // ---------- Rebuild states at planned positions ----------
    private void RebuildStatesWithPositions(
        AnimatorController controller,
        AnimatorControllerLayer layer,
        List<StateSpec> stateSpecs,
        Dictionary<string, Vector2> plannedPositions)
    {
        var sm = layer.stateMachine;

        // 기존 상태 제거
        foreach (var c in sm.states.ToArray())
            sm.RemoveState(c.state);

        if (stateSpecs == null) return;

        foreach (var s in stateSpecs)
        {
            if (s == null || string.IsNullOrEmpty(s.name)) continue;

            if (!plannedPositions.TryGetValue(s.name, out var pos))
                pos = new Vector2(s.posX, s.posY); // 템플릿 좌표 기본값(0,0)

            var st = sm.AddState(s.name, new Vector3(pos.x, pos.y, 0f));
            st.speed = Mathf.Max(0.0001f, s.speed);
            st.writeDefaultValues = s.writeDefaultValues;
            st.mirror = s.mirror;
            if (!string.IsNullOrEmpty(s.tag)) st.tag = s.tag;

            st.motion = BuildMotion(s.motion, layer, controller);
        }
    }

    // ---------- Motion / Clips ----------
    private Motion BuildMotion(MotionSpec m, AnimatorControllerLayer layer, AnimatorController controller)
    {
        if (m == null) return null;

        if (string.Equals(m.type, "Clip", StringComparison.OrdinalIgnoreCase))
            return LoadClip(m.@ref);

        if (string.Equals(m.type, "BlendTree", StringComparison.OrdinalIgnoreCase))
            return BuildBlendTree(m.blendTree, layer, controller);

        return null;
    }

    private AnimationClip LoadClip(RefSpec r)
    {
        if (r == null) return null;
        string path = r.path;

        if (!string.IsNullOrEmpty(r.guid))
        {
            var p = AssetDatabase.GUIDToAssetPath(r.guid);
            if (!string.IsNullOrEmpty(p)) path = p;
        }

        if (string.IsNullOrEmpty(path)) return null;
        return AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
    }

    private BlendTree BuildBlendTree(BlendTreeSpec spec, AnimatorControllerLayer layer, AnimatorController controller)
    {
        var tree = new BlendTree { name = "BlendTree", hideFlags = HideFlags.HideInHierarchy };
        tree.blendType = BlendTreeType.Simple1D;

        if (spec != null && string.Equals(spec.treeType, "1D", StringComparison.OrdinalIgnoreCase))
        {
            tree.blendParameter = spec.blendParameter;
            var children = new List<ChildMotion>();
            foreach (var c in spec.children ?? new List<ChildMotion1D>())
            {
                var clip = LoadClip(c.@ref);
                if (clip == null) continue;
                children.Add(new ChildMotion { motion = clip, threshold = c.threshold, timeScale = 1f });
            }
            tree.children = children.ToArray();
        }
        else
        {
            tree.blendType = BlendTreeType.FreeformDirectional2D;
            if (spec != null)
            {
                tree.blendParameter = spec.blendParameterX;
                tree.blendParameterY = spec.blendParameterY;
            }
            var children = new List<ChildMotion>();
            foreach (var c in spec?.children2D ?? new List<ChildMotion2D>())
            {
                var clip = LoadClip(c.@ref);
                if (clip == null) continue;
                children.Add(new ChildMotion { motion = clip, position = new Vector2(c.posX, c.posY), timeScale = 1f });
            }
            tree.children = children.ToArray();
        }

        AssetDatabase.AddObjectToAsset(tree, controller);
        return tree;
    }

    // ---------- Transitions ----------
    private void ClearAllTransitions(AnimatorControllerLayer layer)
    {
        var sm = layer.stateMachine;

        foreach (var t in sm.anyStateTransitions.ToArray())
            sm.RemoveAnyStateTransition(t);

        foreach (var t in sm.entryTransitions.ToArray())
            sm.RemoveEntryTransition(t);

        foreach (var child in sm.states)
        {
            var st = child.state;
            foreach (var t in st.transitions.ToArray())
                st.RemoveTransition(t);
        }
    }

    private void EnsureEntryTransitions(AnimatorControllerLayer layer, List<TransitionSpec> entries)
    {
        if (entries == null) return;
        foreach (var t in entries)
        {
            if (string.IsNullOrEmpty(t?.to)) continue;
            var to = FindOrCreateState(layer.stateMachine, t.to);
            AnimatorTransition trans = layer.stateMachine.AddEntryTransition(to);
            ApplyTransitionCommon(trans, t);
        }
    }

    private void EnsureAnyStateTransitions(AnimatorControllerLayer layer, List<TransitionSpec> anys)
    {
        if (anys == null) return;
        foreach (var t in anys)
        {
            if (string.IsNullOrEmpty(t?.to)) continue;
            var to = FindOrCreateState(layer.stateMachine, t.to);
            var trans = layer.stateMachine.AddAnyStateTransition(to);
            ApplyTransitionCommon(trans, t);
        }
    }

    private void EnsureTransitions(AnimatorControllerLayer layer, List<TransitionSpec> trs)
    {
        if (trs == null) return;

        foreach (var t in trs)
        {
            if (string.IsNullOrEmpty(t?.from) || string.IsNullOrEmpty(t?.to))
                continue;

            if (string.Equals(t.to, "Exit", StringComparison.OrdinalIgnoreCase))
            {
                var from = FindOrCreateState(layer.stateMachine, t.from);
                var trans = from.AddExitTransition();
                ApplyTransitionCommon(trans, t);
            }
            else
            {
                var from = FindOrCreateState(layer.stateMachine, t.from);
                var to = FindOrCreateState(layer.stateMachine, t.to);
                var trans = from.AddTransition(to);
                ApplyTransitionCommon(trans, t);
            }
        }
    }

    private AnimatorState FindOrCreateState(AnimatorStateMachine sm, string name)
    {
        foreach (var st in sm.states)
            if (st.state.name == name)
                return st.state;
        return sm.AddState(name);
    }

    // AnimatorStateTransition 공통
    private void ApplyTransitionCommon(AnimatorStateTransition trans, TransitionSpec t)
    {
        if (trans == null || t == null) return;

        trans.hasExitTime = t.hasExitTime;
        trans.duration = t.duration;
        trans.exitTime = t.exitTime;
        trans.offset = t.offset;
        trans.hasFixedDuration = t.fixedDuration;

        while (trans.conditions.Length > 0)
            trans.RemoveCondition(trans.conditions[0]);

        foreach (var c in t.conditions ?? new List<ConditionSpec>())
        {
            if (c == null || string.IsNullOrEmpty(c.parameter)) continue;
            trans.AddCondition(ParseConditionMode(c.mode), c.threshold, c.parameter);
        }
    }

    // Entry 전이(AnimatorTransition) 전용(시간 속성 없음)
    private void ApplyTransitionCommon(AnimatorTransition trans, TransitionSpec t)
    {
        if (trans == null || t == null) return;

        if (t.conditions == null || t.conditions.Count == 0)
        {
            trans.conditions = Array.Empty<AnimatorCondition>();
            return;
        }

        var list = new List<AnimatorCondition>(t.conditions.Count);
        foreach (var c in t.conditions)
        {
            if (c == null || string.IsNullOrEmpty(c.parameter)) continue;
            list.Add(new AnimatorCondition
            {
                mode = ParseConditionMode(c.mode),
                parameter = c.parameter,
                threshold = c.threshold
            });
        }
        trans.conditions = list.ToArray();
    }

    private void TrySetDefaultStateFromEntry(AnimatorControllerLayer layer, List<TransitionSpec> entries)
    {
        if (entries == null || entries.Count == 0) return;
        var first = entries.FirstOrDefault(e => !string.IsNullOrEmpty(e?.to));
        if (first == null) return;

        var sm = layer.stateMachine;
        var st = FindOrCreateState(sm, first.to);
        if (st != null) sm.defaultState = st;
    }

    private void PlaceHubs(AnimatorStateMachine sm, AutoLayoutSpec layout)
    {
        sm.anyStatePosition = new Vector3(layout.originX - layout.xStep * 1.5f, layout.originY + layout.yStep * 0.5f, 0f);
        sm.entryPosition = new Vector3(layout.originX - layout.xStep * 1.5f, layout.originY + layout.yStep * 1.5f, 0f);
        sm.exitPosition = new Vector3(layout.originX + layout.xStep * 3.5f, layout.originY + layout.yStep * 0.5f, 0f);
    }

    private AnimatorConditionMode ParseConditionMode(string s)
    {
        switch (s)
        {
            case "If": return AnimatorConditionMode.If;
            case "IfNot": return AnimatorConditionMode.IfNot;
            case "Greater": return AnimatorConditionMode.Greater;
            case "Less": return AnimatorConditionMode.Less;
            case "Equals": return AnimatorConditionMode.Equals;
            case "NotEqual": return AnimatorConditionMode.NotEqual;
            default: return AnimatorConditionMode.If;
        }
    }
}
#endif
