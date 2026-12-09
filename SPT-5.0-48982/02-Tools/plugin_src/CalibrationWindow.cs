using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace KuroDualRig;

public sealed class CalibrationUI : MonoBehaviour
{
    public CalibrationUI(IntPtr pointer) : base(pointer) { }

    private static bool _open;
    private static bool _freezePreview = true;
    private static IntPtr _frozenBody;
    private static bool _cursorSaved;
    private static CursorLockMode _savedCursorLock;
    private static bool _savedCursorVisible;
    private static readonly List<(Animator Animator, float Speed)> FrozenAnimators = new();
    private static Rect _windowRect = new(24f, 32f, 560f, 780f);
    private static Vector2 _scrollPos = Vector2.zero;
    private static GUI.WindowFunction _windowFn;

    private static CalibrationTier _editTier = CalibrationTier.FamilyGripState;
    private static bool _editAimStance;
    private static int _lastRevisionSynced = -1;

    private static GUIStyle _windowStyle;
    private static GUIStyle _boxStyle;
    private static GUIStyle _titleStyle;
    private static GUIStyle _sectionStyle;
    private static GUIStyle _dimStyle;
    private static GUIStyle _activeBtnStyle;
    private static GUIStyle _btnStyle;
    private static GUIStyle _toggleStyle;
    private static GUIStyle _labelStyle;
    private static Texture2D _windowBgTex;
    private static Texture2D _boxBgTex;

    public static bool IsOpen => _open;
    public static bool ShouldBlockPreviewDrag => _open && (PreviewVisualTools.IsGizmoDragging || PreviewVisualTools.IsGizmoHovered);

    private void Update()
    {
        try
        {
            if (KuroDualRigPlugin.CalibrationHotkey.Value.IsDown())
                SetOpen(!_open);

            if (_open)
            {
                if (!_cursorSaved)
                {
                    _savedCursorLock = Cursor.lockState;
                    _savedCursorVisible = Cursor.visible;
                    _cursorSaved = true;
                }
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;

                if (_freezePreview)
                    UpdatePreviewFreeze();
                PreviewVisualTools.TickVisualOverrides(DualRigManager.FindCalibrationTargetState());
            }

            CalibrationStore.FlushIfDue(false);
        }
        catch (Exception ex)
        {
            RestorePreview();
            DualRigManager.LogErrorOnce("CalibrationUI.Update", ex);
        }
    }

    private static void SetOpen(bool open)
    {
        _open = open;
        if (!open)
        {
            RestorePreview();
            PreviewVisualTools.RestoreAll();
            if (_cursorSaved)
            {
                Cursor.lockState = _savedCursorLock;
                Cursor.visible = _savedCursorVisible;
                _cursorSaved = false;
            }
        }
    }

    internal static void ReleasePreview(IntPtr body)
    {
        if (_frozenBody == body) RestorePreview();
    }

    private static void UpdatePreviewFreeze()
    {
        var state = DualRigManager.FindCalibrationTargetState();
        if (state != null && state.BodyPtr == _frozenBody)
            return;

        RestorePreview();
        var view = DualRigManager.FindPreviewView(state?.Body);
        if (view == null)
            return;

        _frozenBody = state.BodyPtr;
        var body = state.Body.transform;
        foreach (var animator in view.GetComponentsInChildren<Animator>(true))
        {
            if (animator == null) continue;
            var animatorRoot = animator.transform;
            if (!body.IsChildOf(animatorRoot) && !animatorRoot.IsChildOf(body))
                continue;
            FrozenAnimators.Add((animator, animator.speed));
            animator.speed = 0f;
        }
    }

    private static void RestorePreview()
    {
        foreach (var entry in FrozenAnimators)
        {
            try
            {
                if (entry.Animator != null) entry.Animator.speed = entry.Speed;
            }
            catch (Exception ex)
            {
                DualRigManager.LogErrorOnce("CalibrationUI.RestorePreview", ex);
            }
        }
        FrozenAnimators.Clear();
        _frozenBody = IntPtr.Zero;
    }

    private void OnDestroy()
    {
        SetOpen(false);
        CalibrationStore.FlushIfDue(true);
    }

    private void OnGUI()
    {
        if (!_open)
            return;

        try
        {
            _windowFn ??= DelegateSupport.ConvertDelegate<GUI.WindowFunction>((Action<int>)DrawWindow);
            EnsureStyles();

            float maxH = Mathf.Min(820f, Screen.height - 32f);
            _windowRect.height = Mathf.Max(420f, maxH);
            _windowRect.x = Mathf.Clamp(_windowRect.x, 0f, Mathf.Max(0f, Screen.width - _windowRect.width));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 0f, Mathf.Max(0f, Screen.height - _windowRect.height));

            var gizmoState = DualRigManager.FindCalibrationTargetState();
            if (gizmoState != null && gizmoState.Body != null)
            {
                string rigId = string.IsNullOrEmpty(gizmoState.CharacterRigId) ? "unknown" : gizmoState.CharacterRigId;
                string gKey = CalibrationStore.BuildKey(rigId, gizmoState.WeaponSig, _editTier, _editAimStance);
                var gVals = CalibrationStore.GetExactEntry(gKey);
                bool gChanged = false;
                PreviewVisualTools.DrawAndHandleGizmo(gizmoState, gKey, ref gVals, ref gChanged, _windowRect);
                if (gChanged)
                {
                    CalibrationStore.SetExactEntry(gKey, gVals);
                    DualRigManager.RefreshAllCalibrationCaches();
                }
            }

            _windowRect = GUI.Window(69275101, _windowRect, _windowFn, "双骨骼握持校准 (KuroDualRig)", _windowStyle);
        }
        catch (Exception ex)
        {
            DualRigManager.LogErrorOnce("CalibrationUI.OnGUI", ex);
        }
    }

    private static void DrawWindow(int id)
    {
        string hotkeyLabel = KuroDualRigPlugin.CalibrationHotkey.Value.ToString();
        bool freeze = GUILayout.Toggle(_freezePreview, " 冻结角色动作（仅菜单预览）", _toggleStyle);
        if (freeze != _freezePreview)
        {
            _freezePreview = freeze;
            if (!freeze) RestorePreview();
        }
        var state = DualRigManager.FindCalibrationTargetState();
        if (state == null || state.Body == null)
        {
            GUILayout.Space(12f);
            GUILayout.Label("未检测到已挂载双骨骼的角色模型。", _titleStyle);
            GUILayout.Label($"请在角色外观选择双骨骼头模与服装，或进入战局/藏身处后按 {hotkeyLabel} 打开。", _dimStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button($"关闭 ({hotkeyLabel})", _btnStyle, GUILayout.Height(28f)))
                SetOpen(false);
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 24f));
            return;
        }

        string rigId = string.IsNullOrEmpty(state.CharacterRigId) ? "unknown" : state.CharacterRigId;
        var sig = state.WeaponSig;

        _scrollPos = GUILayout.BeginScrollView(_scrollPos);

        // 1. Live Recognition Header
        GUILayout.Label("当前识别目标", _sectionStyle);
        GUILayout.BeginVertical(_boxStyle);
        GUILayout.Label($"人物模型: {rigId}  |  已记忆条目: {CalibrationStore.SavedGripCount} 组", _labelStyle);
        string wpnText = string.IsNullOrEmpty(sig.WeaponName)
            ? $"手持: {sig.Family}"
            : $"手持: {sig.WeaponName} ({sig.Family})";
        GUILayout.Label(wpnText, _labelStyle);
        string fgText = string.IsNullOrEmpty(sig.ForegripName)
            ? "前握把: 无"
            : $"前握把: {sig.ForegripName}";
        GUILayout.Label($"{fgText}  |  当前姿态: {(sig.IsAiming ? "瞄准(ADS)" : "常规站持")}", _labelStyle);
        string tierLabel = FormatTier(state.ActiveMatchedTier);
        GUILayout.Label(
            $"生效来源: {tierLabel} ({(state.ActiveMatchedAim ? "瞄准" : "常规")}) | IK误差 L={state.LastLeftPalmErr:F3}m R={state.LastRightPalmErr:F3}m",
            _dimStyle);
        GUILayout.EndVertical();

        // 2. Character Rig Proportions
        GUILayout.Space(6f);
        GUILayout.Label($"人物体型与IK参数 [{rigId}]", _sectionStyle);
        GUILayout.BeginVertical(_boxStyle);
        var rigVals = CalibrationStore.GetOrDefaultRig(rigId);
        bool rigChanged = false;

        rigChanged |= DrawSliderRow("身高比例", ref rigVals.RigScale, CharacterRigValues.MinRigScale, CharacterRigValues.MaxRigScale, CharacterRigValues.DefaultRigScale, "x", "0.000");
        rigChanged |= DrawSliderRow("离地高度微调", ref rigVals.GroundOffsetCm, CharacterRigValues.MinGroundOffsetCm, CharacterRigValues.MaxGroundOffsetCm, CharacterRigValues.DefaultGroundOffsetCm, "cm", "+0.0;-0.0;0.0", 0.5f);
        rigChanged |= DrawSliderRow("肩宽微调(单侧)", ref rigVals.ShoulderWidthCm, -5f, 5f, 0f, "cm", "+0.0;-0.0;0.0", 0.2f);
        rigChanged |= DrawSliderRow("肩高微调", ref rigVals.ShoulderHeightCm, -5f, 5f, 0f, "cm", "+0.0;-0.0;0.0", 0.2f);
        rigChanged |= DrawSliderRow("肩前后微调", ref rigVals.ShoulderForwardCm, -4f, 4f, 0f, "cm", "+0.0;-0.0;0.0", 0.2f);
        rigChanged |= DrawSliderRow("锁骨斜度", ref rigVals.ClavicleSlopeDeg, -20f, 20f, 0f, "°", "+0.0;-0.0;0.0", 1f);
        rigChanged |= DrawSliderRow("手部IK权重", ref rigVals.HandIKWeight, 0.00f, 1.00f, 1.00f, "", "0.00");
        rigChanged |= DrawSliderRow("锁骨前带", ref rigVals.ClaviclePull, 0.00f, 1.00f, 0.35f, "", "0.00");
        rigChanged |= DrawSliderRow("肘外展偏置", ref rigVals.ElbowOutBias, -0.25f, 0.25f, 0.04f, "", "+0.00;-0.00;0.00");
        rigChanged |= DrawSliderRow("胸部贴合", ref rigVals.ChestAnchorWeight, 0f, 1f, CharacterRigValues.DefaultChestAnchor, "", "0.00");
        rigChanged |= DrawSliderRow("躯干前移", ref rigVals.TorsoForwardBias, -0.15f, 0.15f, 0f, "m", "+0.000;-0.000;0.000");
        rigChanged |= DrawSliderRow("最大伸臂", ref rigVals.ArmStretchMax, 0f, 0.06f, CharacterRigValues.DefaultArmStretch, "m", "0.000");
        rigChanged |= DrawSliderRow("自动握点对齐", ref rigVals.AutoGripWeight, 0f, 1f, CharacterRigValues.DefaultAutoGripWeight, "", "0.00");
        rigChanged |= DrawSliderRow("持枪自动包握", ref rigVals.AutoFingerCurlDeg, 0f, CharacterRigValues.MaxAutoFingerCurlDeg, CharacterRigValues.DefaultAutoFingerCurlDeg, "°", "0", 1f, snapToStep: true);

        bool useBodyAxes = GUILayout.Toggle(rigVals.UseBodyCalibrationAxes, " 身体轴向（取消勾选使用屏幕方向）", _toggleStyle);
        if (useBodyAxes != rigVals.UseBodyCalibrationAxes)
        {
            rigVals.UseBodyCalibrationAxes = useBodyAxes;
            rigChanged = true;
        }

        bool nextFinger = GUILayout.Toggle(rigVals.EnableFingerRetarget, " 启用 30 指节弯曲映射 (Digit1..5)", _toggleStyle);
        if (nextFinger != rigVals.EnableFingerRetarget)
        {
            rigVals.EnableFingerRetarget = nextFinger;
            rigChanged = true;
        }
        if (rigChanged)
        {
            CalibrationStore.SetRig(rigId, rigVals);
            DualRigManager.RefreshAllCalibrationCaches();
        }
        GUILayout.EndVertical();

        // 3. Scope & Stance selector
        GUILayout.Space(6f);
        GUILayout.Label("保存层级与状态（优先级: 精确组合 > 枪械 > 大类）", _sectionStyle);
        GUILayout.BeginVertical(_boxStyle);

        bool hasWeaponId = !string.IsNullOrEmpty(sig.WeaponId);
        if (!hasWeaponId && (_editTier == CalibrationTier.Weapon || _editTier == CalibrationTier.ExactCombo))
            _editTier = CalibrationTier.FamilyGripState;

        GUILayout.BeginHorizontal();
        DrawTierButton("大类通用", CalibrationTier.Family, true);
        DrawTierButton(sig.Family == "LongGun" ? (string.IsNullOrEmpty(sig.ForegripId) ? "长枪(无前握)" : "长枪(有前握)") : "大类细分", CalibrationTier.FamilyGripState, true);
        DrawTierButton("当前枪械", CalibrationTier.Weapon, hasWeaponId);
        DrawTierButton("枪+前握把", CalibrationTier.ExactCombo, hasWeaponId);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (DrawToggleButton("常规（全姿态继承）", !_editAimStance))
            _editAimStance = false;
        if (DrawToggleButton("仅瞄准（ADS 独立覆盖）", _editAimStance))
            _editAimStance = true;
        GUILayout.EndHorizontal();

        string editKey = CalibrationStore.BuildKey(rigId, sig, _editTier, _editAimStance);
        var gripVals = CalibrationStore.GetExactEntry(editKey);
        GUILayout.Label($"当前编辑键: {editKey}", _dimStyle);
        GUILayout.EndVertical();

        // 3.5 Preview Visual Helpers & 3D Hand Gizmo
        GUILayout.Space(6f);
        GUILayout.Label("预览辅助与手部 3D 拖拽 (Gizmo)", _sectionStyle);
        GUILayout.BeginVertical(_boxStyle);
        PreviewVisualTools.GizmoEnabled = GUILayout.Toggle(PreviewVisualTools.GizmoEnabled, " 在手部叠加 3D 控制器（直接拖拽调整）", _toggleStyle);
        PreviewVisualTools.ShowFloorGrid = GUILayout.Toggle(PreviewVisualTools.ShowFloorGrid, " 显示地面参考网格（对齐脚底与身高用）", _toggleStyle);

        GUILayout.BeginHorizontal();
        PreviewVisualTools.ShowEftSkeleton = GUILayout.Toggle(PreviewVisualTools.ShowEftSkeleton, " EFT骨架(青)", _toggleStyle);
        PreviewVisualTools.ShowKuroSkeleton = GUILayout.Toggle(PreviewVisualTools.ShowKuroSkeleton, " 模型骨架(绿)", _toggleStyle);
        PreviewVisualTools.ShowRetargetLinks = GUILayout.Toggle(PreviewVisualTools.ShowRetargetLinks, " 重定向虚线(黄)", _toggleStyle);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (DrawToggleButton("操作左手 (Support)", PreviewVisualTools.GizmoUseLeftHand))
            PreviewVisualTools.GizmoUseLeftHand = true;
        if (DrawToggleButton("操作右手 (Primary)", !PreviewVisualTools.GizmoUseLeftHand))
            PreviewVisualTools.GizmoUseLeftHand = false;
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (DrawToggleButton("仅平移箭头", PreviewVisualTools.GizmoMode == 1)) PreviewVisualTools.GizmoMode = 1;
        if (DrawToggleButton("仅旋转圆环", PreviewVisualTools.GizmoMode == 2)) PreviewVisualTools.GizmoMode = 2;
        if (GUILayout.Button("复位视角", _btnStyle, GUILayout.Height(26f)))
            PreviewVisualTools.ResetPreviewCameraView(state);
        GUILayout.EndHorizontal();
        GUILayout.Label("提示：右键旋转俯仰 | 滚轮缩放 | 中键拖动或 WASD+QE 六轴平移 (Shift加速)。", _dimStyle);

        GUILayout.BeginHorizontal();
        GUILayout.Label("预览背景:", _labelStyle, GUILayout.Width(72f));
        for (int i = 0; i < PreviewVisualTools.BgPresetNames.Length; i++)
        {
            if (DrawToggleButton(PreviewVisualTools.BgPresetNames[i], PreviewVisualTools.BgPresetIndex == i))
                PreviewVisualTools.SetBgPreset(i, state);
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("手套高亮:", _labelStyle, GUILayout.Width(72f));
        for (int i = 0; i < PreviewVisualTools.GlovePresetNames.Length; i++)
        {
            if (DrawToggleButton(PreviewVisualTools.GlovePresetNames[i], PreviewVisualTools.GlovePresetIndex == i))
                PreviewVisualTools.SetGlovePreset(i, state);
        }
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();

        // 4. 5-Group Grip Sliders
        GUILayout.Space(6f);
        GUILayout.Label("握持校准（即时生效 · 0.5s 自动保存）", _sectionStyle);
        GUILayout.BeginVertical(_boxStyle);

        bool gripChanged = false;
        GUILayout.Label("副手（左手）握点偏移 (cm)", _sectionStyle);
        gripChanged |= DrawSliderRow("左右 X", ref gripVals.SupportPosX, -GripValues.PositionLimit, GripValues.PositionLimit, 0f, "cm", "+0.0;-0.0;0.0", 0.5f);
        gripChanged |= DrawSliderRow("上下 Y", ref gripVals.SupportPosY, -GripValues.PositionLimit, GripValues.PositionLimit, 0f, "cm", "+0.0;-0.0;0.0", 0.5f);
        gripChanged |= DrawSliderRow("前后 Z", ref gripVals.SupportPosZ, -GripValues.PositionLimit, GripValues.PositionLimit, 0f, "cm", "+0.0;-0.0;0.0", 0.5f);

        GUILayout.Space(4f);
        GUILayout.Label("副手（左手）手腕旋转 (°)", _sectionStyle);
        gripChanged |= DrawSliderRow("俯仰 X", ref gripVals.SupportWristX, -GripValues.WristLimit, GripValues.WristLimit, 0f, "°", "+0.0;-0.0;0.0", 1f);
        gripChanged |= DrawSliderRow("偏航 Y", ref gripVals.SupportWristY, -GripValues.WristLimit, GripValues.WristLimit, 0f, "°", "+0.0;-0.0;0.0", 1f);
        gripChanged |= DrawSliderRow("滚转 Z", ref gripVals.SupportWristZ, -GripValues.WristLimit, GripValues.WristLimit, 0f, "°", "+0.0;-0.0;0.0", 1f);

        GUILayout.Space(4f);
        GUILayout.Label("主手（右手）握点偏移 (cm)", _sectionStyle);
        gripChanged |= DrawSliderRow("左右 X", ref gripVals.PrimaryPosX, -GripValues.PositionLimit, GripValues.PositionLimit, 0f, "cm", "+0.0;-0.0;0.0", 0.5f);
        gripChanged |= DrawSliderRow("上下 Y", ref gripVals.PrimaryPosY, -GripValues.PositionLimit, GripValues.PositionLimit, 0f, "cm", "+0.0;-0.0;0.0", 0.5f);
        gripChanged |= DrawSliderRow("前后 Z", ref gripVals.PrimaryPosZ, -GripValues.PositionLimit, GripValues.PositionLimit, 0f, "cm", "+0.0;-0.0;0.0", 0.5f);

        GUILayout.Space(4f);
        GUILayout.Label("主手（右手）手腕旋转 (°)", _sectionStyle);
        gripChanged |= DrawSliderRow("俯仰 X", ref gripVals.PrimaryWristX, -GripValues.WristLimit, GripValues.WristLimit, 0f, "°", "+0.0;-0.0;0.0", 1f);
        gripChanged |= DrawSliderRow("偏航 Y", ref gripVals.PrimaryWristY, -GripValues.WristLimit, GripValues.WristLimit, 0f, "°", "+0.0;-0.0;0.0", 1f);
        gripChanged |= DrawSliderRow("滚转 Z", ref gripVals.PrimaryWristZ, -GripValues.WristLimit, GripValues.WristLimit, 0f, "°", "+0.0;-0.0;0.0", 1f);

        GUILayout.Space(4f);
        GUILayout.Label("手指松开／握紧增益 (%)", _sectionStyle);
        gripChanged |= DrawSliderRow("左手", ref gripVals.LeftCurlPct, -100f, 100f, 0f, "%", "+0;-0;0");
        gripChanged |= DrawSliderRow("右手", ref gripVals.RightCurlPct, -100f, 100f, 0f, "%", "+0;-0;0");

        if (gripChanged)
        {
            CalibrationStore.SetExactEntry(editKey, gripVals);
            DualRigManager.RefreshAllCalibrationCaches();
        }
        GUILayout.EndVertical();

        GUILayout.EndScrollView();

        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("清空当前层级", _btnStyle, GUILayout.Height(28f)))
        {
            CalibrationStore.SetExactEntry(editKey, default);
            DualRigManager.RefreshAllCalibrationCaches();
        }
        if (GUILayout.Button("立即保存", _btnStyle, GUILayout.Height(28f)))
            CalibrationStore.FlushIfDue(true);
        if (GUILayout.Button($"关闭 ({hotkeyLabel})", _btnStyle, GUILayout.Height(28f)))
            SetOpen(false);
        GUILayout.EndHorizontal();

        if (_lastRevisionSynced != CalibrationStore.Revision)
            _lastRevisionSynced = CalibrationStore.Revision;

        GUI.DragWindow(new Rect(0f, 0f, 10000f, 24f));
    }

    private static bool DrawSliderRow(
        string label,
        ref float value,
        float min,
        float max,
        float resetVal,
        string unit,
        string fmt,
        float step = 0f,
        bool snapToStep = false)
    {
        bool changed = false;
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, _labelStyle, GUILayout.Width(104f));
        float next = GUILayout.HorizontalSlider(value, min, max, GUILayout.ExpandWidth(true));
        if (snapToStep && step > 0f)
            next = Mathf.Round(next / step) * step;
        if (Mathf.Abs(next - value) > 1e-5f)
        {
            value = Mathf.Clamp(next, min, max);
            changed = true;
        }
        GUILayout.Label(value.ToString(fmt) + unit, _labelStyle, GUILayout.Width(68f));
        if (step > 0f)
        {
            if (GUILayout.Button("-", _btnStyle, GUILayout.Width(26f)))
            {
                value = Mathf.Clamp(value - step, min, max);
                changed = true;
            }
            if (GUILayout.Button("+", _btnStyle, GUILayout.Width(26f)))
            {
                value = Mathf.Clamp(value + step, min, max);
                changed = true;
            }
        }
        if (GUILayout.Button("复位", _btnStyle, GUILayout.Width(48f)))
        {
            value = resetVal;
            changed = true;
        }
        GUILayout.EndHorizontal();
        return changed;
    }

    private static void DrawTierButton(string label, CalibrationTier tier, bool enabled)
    {
        bool prev = GUI.enabled;
        GUI.enabled = enabled;
        bool active = _editTier == tier;
        if (GUILayout.Button(label, active ? _activeBtnStyle : _btnStyle, GUILayout.Height(26f)))
            _editTier = tier;
        GUI.enabled = prev;
    }

    private static bool DrawToggleButton(string label, bool active)
    {
        return GUILayout.Button(label, active ? _activeBtnStyle : _btnStyle, GUILayout.Height(26f));
    }

    private static string FormatTier(CalibrationTier tier) => tier switch
    {
        CalibrationTier.ExactCombo => "精确组合",
        CalibrationTier.Weapon => "当前枪械",
        CalibrationTier.FamilyGripState => "大类细分",
        _ => "大类通用"
    };

    private static Texture2D MakeSolidTex(Color c)
    {
        var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        t.hideFlags = HideFlags.HideAndDontSave;
        t.SetPixels(new[] { c, c, c, c });
        t.Apply();
        return t;
    }

    private static void EnsureStyles()
    {
        if (_titleStyle != null)
            return;

        _windowBgTex = MakeSolidTex(new Color(0.10f, 0.11f, 0.14f, 0.98f));
        _boxBgTex = MakeSolidTex(new Color(0.14f, 0.15f, 0.19f, 0.98f));

        _windowStyle = new GUIStyle(GUI.skin.window)
        {
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            padding = new RectOffset(10, 10, 26, 10),
        };
        _windowStyle.normal.background = _windowBgTex;
        _windowStyle.onNormal.background = _windowBgTex;
        _windowStyle.focused.background = _windowBgTex;
        _windowStyle.onFocused.background = _windowBgTex;
        _windowStyle.active.background = _windowBgTex;
        _windowStyle.onActive.background = _windowBgTex;
        _windowStyle.normal.textColor = Color.white;
        _windowStyle.onNormal.textColor = Color.white;

        _boxStyle = new GUIStyle(GUI.skin.box) { padding = new RectOffset(8, 8, 6, 6) };
        _boxStyle.normal.background = _boxBgTex;

        _labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 14 };
        _titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
        _sectionStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
        _dimStyle = new GUIStyle(GUI.skin.label) { fontSize = 13 };
        _dimStyle.normal.textColor = new Color(0.75f, 0.80f, 0.85f, 1f);

        _btnStyle = new GUIStyle(GUI.skin.button) { fontSize = 13 };
        _toggleStyle = new GUIStyle(GUI.skin.toggle) { fontSize = 14 };

        _activeBtnStyle = new GUIStyle(GUI.skin.button) { fontSize = 13, fontStyle = FontStyle.Bold };
        _activeBtnStyle.normal.textColor = new Color(0.35f, 0.95f, 0.55f, 1f);
        _activeBtnStyle.hover.textColor = new Color(0.45f, 1.00f, 0.65f, 1f);
    }
}
