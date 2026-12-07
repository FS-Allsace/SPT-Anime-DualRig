using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace KuroDualRig;

internal static class PreviewVisualTools
{
    public static readonly string[] BgPresetNames = { "默认黑", "深灰", "中灰", "浅灰", "亮白", "绿幕" };
    private static readonly Color[] BgPresetColors =
    {
        Color.black,
        new Color(0.22f, 0.22f, 0.24f, 1f),
        new Color(0.45f, 0.45f, 0.48f, 1f),
        new Color(0.72f, 0.72f, 0.75f, 1f),
        new Color(0.92f, 0.92f, 0.92f, 1f),
        new Color(0.14f, 0.56f, 0.24f, 1f),
    };

    public static readonly string[] GlovePresetNames = { "原材质", "亮橙", "亮青", "纯白" };
    private static readonly Color[] GlovePresetColors =
    {
        Color.white,
        new Color(1.00f, 0.48f, 0.08f, 1f),
        new Color(0.12f, 0.92f, 1.00f, 1f),
        new Color(0.96f, 0.96f, 0.96f, 1f),
    };

    public static int BgPresetIndex { get; private set; }
    public static int GlovePresetIndex { get; private set; }

    public static bool GizmoEnabled = true;
    public static bool GizmoUseLeftHand = true; // true = Support (Left), false = Primary (Right)
    public static int GizmoMode = 1; // 1 = Move arrows only, 2 = Rotate rings only (mutually exclusive)
    public static bool ShowFloorGrid = true;
    public static bool ShowEftSkeleton = false;
    public static bool ShowKuroSkeleton = false;
    public static bool ShowRetargetLinks = false;

    public static bool IsGizmoHovered => _hoveredHandle >= 0;
    public static bool IsGizmoDragging => _activeHandle >= 0;

    private struct CamBackup
    {
        public Camera Cam;
        public CameraClearFlags ClearFlags;
        public Color BgColor;
        public Vector3 Pos;
        public Quaternion Rot;
        public float Fov;
    }

    private struct RendererMatBackup
    {
        public Renderer Rend;
        public Material[] OrigShared;
        public Material[] TempMats;
    }

    private static readonly Dictionary<int, CamBackup> CamBackups = new();
    private static readonly Dictionary<int, List<RendererMatBackup>> GloveBackupsByBody = new();
    private static readonly Texture2D[] SolidTextures = new Texture2D[4];

    private static RawImage _cachedRawImage;
    private static Texture _cachedTargetTex;
    private static int _nextRawImageScanFrame;

    private static Texture2D _lineTex;
    private static int _hoveredHandle = -1; // 0,1,2=PosX,Y,Z ; 3,4,5=RotX,Y,Z
    private static int _activeHandle = -1;
    private static Vector2 _dragLastMouseGui;
    private static Vector2 _dragAxisScreenDir;
    private static float _dragPxPerCm = 12f;

    private static float _previewPitchDeg;
    private static float _previewFovDelta;
    private static Vector3 _previewPanOffset;
    private static bool _camOrbitDragging;
    private static bool _camPanDragging;
    private static Vector2 _camOrbitLastMouse;
    private static Vector2 _camPanLastMouse;

    public static void SetBgPreset(int index, DualRigState state)
    {
        BgPresetIndex = Mathf.Clamp(index, 0, BgPresetColors.Length - 1);
        ApplyBgToState(state);
    }

    public static void SetGlovePreset(int index, DualRigState state)
    {
        GlovePresetIndex = Mathf.Clamp(index, 0, GlovePresetColors.Length - 1);
        ApplyGloveToState(state);
    }

    private static int _lastTargetBodyId;

    public static void TickVisualOverrides(DualRigState state)
    {
        if (state == null || state.Body == null) return;
        if (_lastTargetBodyId != state.BodyId)
        {
            _lastTargetBodyId = state.BodyId;
            _cachedRawImage = null;
            _cachedTargetTex = null;
            _nextRawImageScanFrame = 0;
        }
        ApplyCameraOverrides(state);
        if (GlovePresetIndex > 0) ApplyGloveToState(state);
    }

    public static void ResetPreviewCameraView(DualRigState state)
    {
        _previewPitchDeg = 0f;
        _previewFovDelta = 0f;
        _previewPanOffset = Vector3.zero;
        _camOrbitDragging = false;
        _camPanDragging = false;
        if (state != null) ApplyCameraOverrides(state);
    }

    public static void RestoreAll()
    {
        RestoreAllCameras();
        var keys = new List<int>(GloveBackupsByBody.Keys);
        for (int i = 0; i < keys.Count; i++)
            RestoreGlovesForBody(keys[i]);
        _hoveredHandle = -1;
        _activeHandle = -1;
        _camOrbitDragging = false;
        _camPanDragging = false;
        _previewPitchDeg = 0f;
        _previewFovDelta = 0f;
        _previewPanOffset = Vector3.zero;
        _lastTargetBodyId = 0;
        _cachedRawImage = null;
        _cachedTargetTex = null;
    }

    public static void RestoreForBody(int bodyId)
    {
        RestoreGlovesForBody(bodyId);
    }

    private static void ApplyBgToState(DualRigState state)
    {
        ApplyCameraOverrides(state);
    }

    private static void ApplyCameraOverrides(DualRigState state)
    {
        if (state == null || state.Body == null) return;
        if (DualRigManager.FindPreviewView(state.Body) == null) return;
        var cam = DualRigManager.ResolvePreviewCamera(state);
        if (cam == null) return;

        int id = cam.GetInstanceID();
        if (!CamBackups.TryGetValue(id, out var bk))
        {
            bk = new CamBackup
            {
                Cam = cam,
                ClearFlags = cam.clearFlags,
                BgColor = cam.backgroundColor,
                Pos = cam.transform.position,
                Rot = cam.transform.rotation,
                Fov = cam.fieldOfView,
            };
            CamBackups[id] = bk;
        }

        if (BgPresetIndex == 0)
        {
            cam.clearFlags = bk.ClearFlags;
            cam.backgroundColor = bk.BgColor;
        }
        else
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = BgPresetColors[BgPresetIndex];
        }

        Vector3 pivot = state.Body.transform.position + Vector3.up * 0.95f;
        Quaternion pitchRot = Quaternion.AngleAxis(_previewPitchDeg, bk.Rot * Vector3.right);
        cam.transform.position = pivot + pitchRot * (bk.Pos - pivot) + _previewPanOffset;
        cam.transform.rotation = pitchRot * bk.Rot;
        cam.fieldOfView = Mathf.Clamp(bk.Fov + _previewFovDelta, 10f, 55f);
    }

    private static void RestoreAllCameras()
    {
        foreach (var kv in CamBackups)
        {
            var bk = kv.Value;
            if (bk.Cam != null)
            {
                bk.Cam.clearFlags = bk.ClearFlags;
                bk.Cam.backgroundColor = bk.BgColor;
                bk.Cam.transform.position = bk.Pos;
                bk.Cam.transform.rotation = bk.Rot;
                bk.Cam.fieldOfView = bk.Fov;
            }
        }
        CamBackups.Clear();
    }

    private static Texture2D GetSolidTex(int presetIdx)
    {
        if (SolidTextures[presetIdx] != null) return SolidTextures[presetIdx];
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        Color col = GlovePresetColors[presetIdx];
        tex.SetPixels(new[] { col, col, col, col });
        tex.Apply();
        SolidTextures[presetIdx] = tex;
        return tex;
    }

    private static bool IsGloveSlot(Material mat, int slotIndex, Renderer rend)
    {
        if (mat == null) return false;
        string mn = (mat.name ?? "").ToLowerInvariant();
        if (mn.Contains("glove") || mn.Contains("hand")) return true;
        // KuroDualRig40743 / KuroDressMix Upper slot 3 is Cth1-Glove
        if (mn.Contains("upper_3") || (rend != null && rend.name.Equals("upper", StringComparison.OrdinalIgnoreCase) && slotIndex == 3))
            return true;
        return false;
    }

    private static void ApplyGloveToState(DualRigState state)
    {
        if (state == null || state.Body == null) return;
        int bodyId = state.BodyId;
        if (GlovePresetIndex == 0)
        {
            RestoreGlovesForBody(bodyId);
            return;
        }

        if (!GloveBackupsByBody.TryGetValue(bodyId, out var list))
        {
            list = new List<RendererMatBackup>();
            GloveBackupsByBody[bodyId] = list;
        }

        var existingRenderers = new HashSet<Renderer>();
        for (int i = 0; i < list.Count; i++)
            if (list[i].Rend != null) existingRenderers.Add(list[i].Rend);

        var tex = GetSolidTex(GlovePresetIndex);
        var smrs = state.Body.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        for (int r = 0; r < smrs.Length; r++)
        {
            var smr = smrs[r];
            if (smr == null) continue;

            if (!existingRenderers.Contains(smr))
            {
                var orig = smr.sharedMaterials;
                if (orig == null || orig.Length == 0) continue;

                bool hasGlove = false;
                var temp = new Material[orig.Length];
                for (int i = 0; i < orig.Length; i++)
                {
                    if (IsGloveSlot(orig[i], i, smr))
                    {
                        hasGlove = true;
                        var m = new Material(orig[i]);
                        m.mainTexture = tex;
                        if (m.HasProperty("_HasBump")) m.SetFloat("_HasBump", 0f);
                        if (m.HasProperty("_HasRMO")) m.SetFloat("_HasRMO", 0f);
                        if (m.HasProperty("_HasMatcap")) m.SetFloat("_HasMatcap", 0f);
                        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 0f);
                        if (m.HasProperty("_CharLight")) m.SetFloat("_CharLight", 1.35f);
                        if (m.HasProperty("_CustomAmbient")) m.SetFloat("_CustomAmbient", 0.90f);
                        temp[i] = m;
                    }
                    else
                    {
                        temp[i] = orig[i];
                    }
                }
                if (!hasGlove) continue;

                smr.sharedMaterials = temp;
                list.Add(new RendererMatBackup { Rend = smr, OrigShared = orig, TempMats = temp });
                existingRenderers.Add(smr);
            }
            else
            {
                for (int k = 0; k < list.Count; k++)
                {
                    if (list[k].Rend != smr) continue;
                    var b = list[k];
                    for (int i = 0; i < b.TempMats.Length; i++)
                    {
                        if (b.TempMats[i] != null && b.TempMats[i] != b.OrigShared[i])
                            b.TempMats[i].mainTexture = tex;
                    }
                }
            }
        }
    }

    private static void RestoreGlovesForBody(int bodyId)
    {
        if (!GloveBackupsByBody.TryGetValue(bodyId, out var list)) return;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (b.Rend != null && b.OrigShared != null)
                b.Rend.sharedMaterials = b.OrigShared;
            if (b.TempMats != null && b.OrigShared != null)
            {
                for (int m = 0; m < b.TempMats.Length; m++)
                    if (b.TempMats[m] != null && b.TempMats[m] != b.OrigShared[m])
                        UnityEngine.Object.Destroy(b.TempMats[m]);
            }
        }
        GloveBackupsByBody.Remove(bodyId);
    }

    public static void DrawAndHandleGizmo(
        DualRigState state,
        string editKey,
        ref GripValues gripVals,
        ref bool gripChanged,
        Rect windowRect)
    {
        if (!GizmoEnabled || state == null || state.Body == null)
        {
            _hoveredHandle = -1;
            _activeHandle = -1;
            return;
        }

        Transform palm = GizmoUseLeftHand ? state.LeftArm.KuroPalm : state.RightArm.KuroPalm;
        if (palm == null)
        {
            _hoveredHandle = -1;
            _activeHandle = -1;
            return;
        }

        Camera cam = DualRigManager.ResolvePreviewCamera(state);
        if (cam == null) return;
        if (!TryGetCameraGuiRect(cam, out Rect guiRect)) return;

        HandlePreviewCameraInput(state, cam, guiRect, windowRect);
        if (ShowFloorGrid && DualRigManager.FindPreviewView(state.Body) != null)
            DrawFloorGrid(state, cam, guiRect);
        if (ShowEftSkeleton || ShowKuroSkeleton || ShowRetargetLinks)
            DrawSkeletonOverlays(state, cam, guiRect);

        Vector3 origin3 = palm.position;
        if (!WorldToGui(cam, guiRect, origin3, out Vector2 origin2)) return;

        Quaternion basis = DualRigManager.GetCalibrationBasis(state, state.Body.transform, true);
        Vector3 axX = basis * Vector3.right;
        Vector3 axY = basis * Vector3.up;
        Vector3 axZ = basis * Vector3.forward;

        Vector3[] axes = { axX, axY, axZ };
        Color[] axisColors =
        {
            new Color(1.00f, 0.28f, 0.28f, 0.95f),
            new Color(0.28f, 1.00f, 0.38f, 0.95f),
            new Color(0.32f, 0.68f, 1.00f, 0.95f),
        };
        string[] axisLabels = { "X", "Y", "Z" };

        bool showMove = GizmoMode == 1;
        bool showRot = GizmoMode == 2;

        const float arrowLenM = 0.11f; // 11cm arrow
        const float ringRadM = 0.068f; // 6.8cm ring
        const int ringSegs = 36;

        var arrowTips = new Vector2[3];
        var arrowValid = new bool[3];
        if (showMove)
        {
            for (int a = 0; a < 3; a++)
                arrowValid[a] = WorldToGui(cam, guiRect, origin3 + axes[a] * arrowLenM, out arrowTips[a]);
        }

        var ringPts = new Vector2[3][];
        var ringValid = new bool[3];
        if (showRot)
        {
            Vector3[] uVecs = { axY, axZ, axX };
            Vector3[] vVecs = { axZ, axX, axY };
            for (int a = 0; a < 3; a++)
            {
                ringPts[a] = new Vector2[ringSegs + 1];
                bool ok = true;
                for (int s = 0; s <= ringSegs; s++)
                {
                    float ang = (s / (float)ringSegs) * Mathf.PI * 2f;
                    Vector3 wp = origin3 + (uVecs[a] * Mathf.Cos(ang) + vVecs[a] * Mathf.Sin(ang)) * ringRadM;
                    if (!WorldToGui(cam, guiRect, wp, out ringPts[a][s]))
                    {
                        ok = false;
                        break;
                    }
                }
                ringValid[a] = ok;
            }
        }

        // Mouse hit-testing & dragging (only outside F11 window)
        Event ev = Event.current;
        Vector2 mouseGui = ev != null ? ev.mousePosition : Vector2.zero;
        bool overWindow = windowRect.Contains(mouseGui);
        bool inPreview = guiRect.Contains(mouseGui);

        if (_activeHandle < 0)
        {
            _hoveredHandle = -1;
            if (!overWindow && inPreview)
            {
                float bestDist = 11f;
                if (showMove)
                {
                    for (int a = 0; a < 3; a++)
                    {
                        if (!arrowValid[a]) continue;
                        float d = DistPointToSeg(mouseGui, origin2, arrowTips[a]);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            _hoveredHandle = a;
                        }
                    }
                }
                if (showRot)
                {
                    for (int a = 0; a < 3; a++)
                    {
                        if (!ringValid[a]) continue;
                        for (int s = 0; s < ringSegs; s++)
                        {
                            float d = DistPointToSeg(mouseGui, ringPts[a][s], ringPts[a][s + 1]);
                            if (d < bestDist)
                            {
                                bestDist = d;
                                _hoveredHandle = 3 + a;
                            }
                        }
                    }
                }
            }
        }

        if (ev != null)
        {
            if (ev.type == EventType.MouseDown && ev.button == 0 && _hoveredHandle >= 0 && !overWindow)
            {
                _activeHandle = _hoveredHandle;
                _dragLastMouseGui = mouseGui;
                if (_activeHandle < 3)
                {
                    Vector2 diff = arrowTips[_activeHandle] - origin2;
                    float pxLen = Mathf.Max(8f, diff.magnitude);
                    _dragAxisScreenDir = diff / pxLen;
                    _dragPxPerCm = pxLen / (arrowLenM * 100f);
                }
                else
                {
                    int ra = _activeHandle - 3;
                    int bestSeg = 0;
                    float bestSegD = float.MaxValue;
                    for (int s = 0; s < ringSegs; s++)
                    {
                        float d = DistPointToSeg(mouseGui, ringPts[ra][s], ringPts[ra][s + 1]);
                        if (d < bestSegD) { bestSegD = d; bestSeg = s; }
                    }
                    Vector2 tan = ringPts[ra][bestSeg + 1] - ringPts[ra][bestSeg];
                    _dragAxisScreenDir = tan.sqrMagnitude > 1e-4f ? tan.normalized : Vector2.right;
                }
                ev.Use();
            }
            else if (ev.type == EventType.MouseDrag && ev.button == 0 && _activeHandle >= 0)
            {
                Vector2 deltaGui = mouseGui - _dragLastMouseGui;
                _dragLastMouseGui = mouseGui;
                float proj = Vector2.Dot(deltaGui, _dragAxisScreenDir);

                if (_activeHandle < 3)
                {
                    float deltaCm = proj / Mathf.Max(1.5f, _dragPxPerCm);
                    ApplyPosDelta(ref gripVals, GizmoUseLeftHand, _activeHandle, deltaCm);
                    gripChanged = true;
                }
                else
                {
                    float deltaDeg = proj * 0.65f;
                    ApplyRotDelta(ref gripVals, GizmoUseLeftHand, _activeHandle - 3, deltaDeg);
                    gripChanged = true;
                }
                ev.Use();
            }
            else if (ev.type == EventType.MouseUp && ev.button == 0 && _activeHandle >= 0)
            {
                _activeHandle = -1;
                ev.Use();
            }
        }

        // Draw rings first, then arrows on top
        if (showRot)
        {
            for (int a = 0; a < 3; a++)
            {
                if (!ringValid[a]) continue;
                bool hl = _activeHandle == 3 + a || (_activeHandle < 0 && _hoveredHandle == 3 + a);
                Color col = hl ? Color.yellow : new Color(axisColors[a].r, axisColors[a].g, axisColors[a].b, 0.78f);
                float w = hl ? 3.0f : 1.8f;
                for (int s = 0; s < ringSegs; s++)
                    DrawLine(ringPts[a][s], ringPts[a][s + 1], col, w);
            }
        }

        if (showMove)
        {
            for (int a = 0; a < 3; a++)
            {
                if (!arrowValid[a]) continue;
                bool hl = _activeHandle == a || (_activeHandle < 0 && _hoveredHandle == a);
                Color col = hl ? Color.yellow : axisColors[a];
                float w = hl ? 3.8f : 2.6f;
                Vector2 tip = arrowTips[a];
                DrawLine(origin2, tip, col, w);

                Vector2 dir = tip - origin2;
                if (dir.sqrMagnitude > 16f)
                {
                    dir.Normalize();
                    Vector2 perp = new Vector2(-dir.y, dir.x);
                    DrawLine(tip, tip - dir * 10f + perp * 4.5f, col, w);
                    DrawLine(tip, tip - dir * 10f - perp * 4.5f, col, w);
                }

                GUI.color = col;
                GUI.Label(new Rect(tip.x + 5f, tip.y - 9f, 22f, 20f), axisLabels[a]);
                GUI.color = Color.white;
            }
        }

        // Center pivot dot
        DrawLine(origin2 - new Vector2(3f, 0f), origin2 + new Vector2(3f, 0f), Color.white, 4f);
    }

    private static void HandlePreviewCameraInput(DualRigState state, Camera cam, Rect guiRect, Rect windowRect)
    {
        if (DualRigManager.FindPreviewView(state.Body) == null) return;
        Event ev = Event.current;
        if (ev == null) return;

        Vector2 mouseGui = ev.mousePosition;
        bool overWindow = windowRect.Contains(mouseGui);
        bool inPreview = guiRect.Contains(mouseGui);

        if (ev.type == EventType.ScrollWheel && inPreview && !overWindow)
        {
            _previewFovDelta = Mathf.Clamp(_previewFovDelta + ev.delta.y * 1.6f, -24f, 22f);
            ApplyCameraOverrides(state);
            ev.Use();
        }
        else if (ev.type == EventType.MouseDown && ev.button == 1 && inPreview && !overWindow)
        {
            _camOrbitDragging = true;
            _camOrbitLastMouse = mouseGui;
            ev.Use();
        }
        else if (ev.type == EventType.MouseDrag && ev.button == 1 && _camOrbitDragging)
        {
            Vector2 delta = mouseGui - _camOrbitLastMouse;
            _camOrbitLastMouse = mouseGui;
            _previewPitchDeg = Mathf.Clamp(_previewPitchDeg + delta.y * 0.28f, -35f, 45f);
            state.Body.transform.Rotate(Vector3.up, -delta.x * 0.45f, Space.World);
            ApplyCameraOverrides(state);
            ev.Use();
        }
        else if (ev.type == EventType.MouseUp && ev.button == 1 && _camOrbitDragging)
        {
            _camOrbitDragging = false;
            ev.Use();
        }
        else if (ev.type == EventType.MouseDown && ev.button == 2 && inPreview && !overWindow)
        {
            _camPanDragging = true;
            _camPanLastMouse = mouseGui;
            ev.Use();
        }
        else if (ev.type == EventType.MouseDrag && ev.button == 2 && _camPanDragging)
        {
            Vector2 delta = mouseGui - _camPanLastMouse;
            _camPanLastMouse = mouseGui;
            float panScale = 0.0022f;
            _previewPanOffset += (-cam.transform.right * delta.x + cam.transform.up * delta.y) * panScale;
            ApplyCameraOverrides(state);
            ev.Use();
        }
        else if (ev.type == EventType.MouseUp && ev.button == 2 && _camPanDragging)
        {
            _camPanDragging = false;
            ev.Use();
        }

        // 6-axis WASD + Q/E camera translation in Repaint when preview is active
        if (ev.type == EventType.Repaint && (inPreview || !overWindow))
        {
            float spd = (Input.GetKey(KeyCode.LeftShift) ? 1.4f : 0.65f) * Time.unscaledDeltaTime;
            Vector3 move = Vector3.zero;
            if (Input.GetKey(KeyCode.W)) move += cam.transform.forward;
            if (Input.GetKey(KeyCode.S)) move -= cam.transform.forward;
            if (Input.GetKey(KeyCode.D)) move += cam.transform.right;
            if (Input.GetKey(KeyCode.A)) move -= cam.transform.right;
            if (Input.GetKey(KeyCode.E)) move += Vector3.up;
            if (Input.GetKey(KeyCode.Q)) move -= Vector3.up;
            if (move.sqrMagnitude > 1e-6f)
            {
                _previewPanOffset += move.normalized * spd;
                ApplyCameraOverrides(state);
            }
        }
    }

    private static void DrawSkeletonOverlays(DualRigState state, Camera cam, Rect guiRect)
    {
        if (ShowEftSkeleton && state.Body != null && state.Body.SkeletonRootJoint != null)
        {
            Color eftCol = new Color(0.25f, 0.80f, 1.00f, 0.82f);
            var rootTf = state.Body.SkeletonRootJoint.transform;
            var all = rootTf.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                var t = all[i];
                if (t == null || t.parent == null || t == rootTf) continue;
                if (!t.name.StartsWith("Base Human", StringComparison.Ordinal)) continue;
                if (t.parent != rootTf && !t.parent.name.StartsWith("Base Human", StringComparison.Ordinal)) continue;
                if (WorldToGui(cam, guiRect, t.parent.position, out Vector2 a) &&
                    WorldToGui(cam, guiRect, t.position, out Vector2 b))
                    DrawLine(a, b, eftCol, 1.6f);
            }
        }

        if (ShowKuroSkeleton && state.SharedSkeletonRoot != null)
        {
            Color kuroCol = new Color(0.35f, 1.00f, 0.45f, 0.88f);
            var rootTf = state.SharedSkeletonRoot;
            foreach (var kv in state.BoneByName)
            {
                var t = kv.Value;
                if (t == null || t.parent == null || t.parent == rootTf) continue;
                if (!state.BoneByName.ContainsKey(t.parent.name)) continue;
                if (WorldToGui(cam, guiRect, t.parent.position, out Vector2 a) &&
                    WorldToGui(cam, guiRect, t.position, out Vector2 b))
                    DrawLine(a, b, kuroCol, 1.8f);
            }
        }

        if (ShowRetargetLinks)
        {
            Color linkCol = new Color(1.00f, 0.88f, 0.20f, 0.92f);
            var pairs = state.RetargetPairs;
            for (int i = 0; i < pairs.Count; i++)
            {
                var p = pairs[i];
                if (p.EftBone == null || p.KuroBone == null) continue;
                if (WorldToGui(cam, guiRect, p.EftBone.position, out Vector2 a) &&
                    WorldToGui(cam, guiRect, p.KuroBone.position, out Vector2 b))
                {
                    DrawDashedLine(a, b, linkCol, 1.8f, 6f, 4f);
                    DrawLine(a - new Vector2(2f, 0f), a + new Vector2(2f, 0f), new Color(0.25f, 0.80f, 1.00f, 0.95f), 4f);
                    DrawLine(b - new Vector2(2f, 0f), b + new Vector2(2f, 0f), new Color(0.35f, 1.00f, 0.45f, 0.95f), 4f);
                }
            }
        }
    }

    private static void DrawDashedLine(Vector2 a, Vector2 b, Color color, float width, float dashLen, float gapLen)
    {
        Vector2 d = b - a;
        float total = d.magnitude;
        if (total < 1f) return;
        Vector2 dir = d / total;
        float pos = 0f;
        while (pos < total)
        {
            float end = Mathf.Min(pos + dashLen, total);
            DrawLine(a + dir * pos, a + dir * end, color, width);
            pos = end + gapLen;
        }
    }

    private static void DrawFloorGrid(DualRigState state, Camera cam, Rect guiRect)
    {
        Vector3 basePos = state.Body.transform.position;
        const float half = 0.40f;
        const float step = 0.20f;
        Color gridCol = new Color(0.35f, 0.85f, 0.65f, 0.45f);
        Color axisCol = new Color(0.55f, 1.00f, 0.78f, 0.78f);

        for (float d = -half; d <= half + 0.001f; d += step)
        {
            bool isCenter = Mathf.Abs(d) < 0.01f;
            Color c = isCenter ? axisCol : gridCol;
            float w = isCenter ? 1.8f : 1.0f;
            if (WorldToGui(cam, guiRect, basePos + new Vector3(-half, 0f, d), out Vector2 a1) &&
                WorldToGui(cam, guiRect, basePos + new Vector3(half, 0f, d), out Vector2 b1))
                DrawLine(a1, b1, c, w);
            if (WorldToGui(cam, guiRect, basePos + new Vector3(d, 0f, -half), out Vector2 a2) &&
                WorldToGui(cam, guiRect, basePos + new Vector3(d, 0f, half), out Vector2 b2))
                DrawLine(a2, b2, c, w);
        }

        if (WorldToGui(cam, guiRect, basePos + new Vector3(0f, 0f, half), out Vector2 lblPt))
        {
            Color prev = GUI.color;
            GUI.color = axisCol;
            GUI.Label(new Rect(lblPt.x - 36f, lblPt.y + 2f, 110f, 22f), "地面基准 (Y=0)");
            GUI.color = prev;
        }
    }

    private static void ApplyPosDelta(ref GripValues g, bool left, int axis, float deltaCm)
    {
        if (left)
        {
            if (axis == 0) g.SupportPosX = Mathf.Clamp(g.SupportPosX + deltaCm, -GripValues.PositionLimit, GripValues.PositionLimit);
            else if (axis == 1) g.SupportPosY = Mathf.Clamp(g.SupportPosY + deltaCm, -GripValues.PositionLimit, GripValues.PositionLimit);
            else g.SupportPosZ = Mathf.Clamp(g.SupportPosZ + deltaCm, -GripValues.PositionLimit, GripValues.PositionLimit);
        }
        else
        {
            if (axis == 0) g.PrimaryPosX = Mathf.Clamp(g.PrimaryPosX + deltaCm, -GripValues.PositionLimit, GripValues.PositionLimit);
            else if (axis == 1) g.PrimaryPosY = Mathf.Clamp(g.PrimaryPosY + deltaCm, -GripValues.PositionLimit, GripValues.PositionLimit);
            else g.PrimaryPosZ = Mathf.Clamp(g.PrimaryPosZ + deltaCm, -GripValues.PositionLimit, GripValues.PositionLimit);
        }
    }

    private static void ApplyRotDelta(ref GripValues g, bool left, int axis, float deltaDeg)
    {
        if (left)
        {
            if (axis == 0) g.SupportWristX = Mathf.Clamp(g.SupportWristX + deltaDeg, -GripValues.WristLimit, GripValues.WristLimit);
            else if (axis == 1) g.SupportWristY = Mathf.Clamp(g.SupportWristY + deltaDeg, -GripValues.WristLimit, GripValues.WristLimit);
            else g.SupportWristZ = Mathf.Clamp(g.SupportWristZ + deltaDeg, -GripValues.WristLimit, GripValues.WristLimit);
        }
        else
        {
            if (axis == 0) g.PrimaryWristX = Mathf.Clamp(g.PrimaryWristX + deltaDeg, -GripValues.WristLimit, GripValues.WristLimit);
            else if (axis == 1) g.PrimaryWristY = Mathf.Clamp(g.PrimaryWristY + deltaDeg, -GripValues.WristLimit, GripValues.WristLimit);
            else g.PrimaryWristZ = Mathf.Clamp(g.PrimaryWristZ + deltaDeg, -GripValues.WristLimit, GripValues.WristLimit);
        }
    }

    private static bool TryGetCameraGuiRect(Camera cam, out Rect guiRect)
    {
        if (cam.targetTexture == null)
        {
            guiRect = new Rect(0f, 0f, Screen.width, Screen.height);
            return true;
        }

        if (_cachedRawImage == null || !_cachedRawImage.gameObject.activeInHierarchy || _cachedTargetTex != cam.targetTexture || Time.frameCount >= _nextRawImageScanFrame)
        {
            _nextRawImageScanFrame = Time.frameCount + 30;
            _cachedRawImage = null;
            _cachedTargetTex = cam.targetTexture;
            var all = UnityEngine.Object.FindObjectsOfType<RawImage>();
            for (int i = 0; i < all.Length; i++)
            {
                var ri = all[i];
                if (ri != null && ri.gameObject.activeInHierarchy && ri.texture == cam.targetTexture)
                {
                    _cachedRawImage = ri;
                    break;
                }
            }
        }

        if (_cachedRawImage == null)
        {
            guiRect = default;
            return false;
        }

        var corners = new Vector3[4];
        _cachedRawImage.rectTransform.GetWorldCorners(corners);
        var canvas = _cachedRawImage.canvas;
        Camera uiCam = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay) ? canvas.worldCamera : null;

        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 max = new Vector2(float.MinValue, float.MinValue);
        for (int i = 0; i < 4; i++)
        {
            Vector2 sp = RectTransformUtility.WorldToScreenPoint(uiCam, corners[i]);
            min = Vector2.Min(min, sp);
            max = Vector2.Max(max, sp);
        }

        guiRect = new Rect(min.x, Screen.height - max.y, max.x - min.x, max.y - min.y);
        return guiRect.width > 8f && guiRect.height > 8f;
    }

    private static bool WorldToGui(Camera cam, Rect guiRect, Vector3 worldPos, out Vector2 guiPt)
    {
        Vector3 vp = cam.WorldToViewportPoint(worldPos);
        if (vp.z <= 0.01f)
        {
            guiPt = default;
            return false;
        }
        guiPt = new Vector2(
            Mathf.Lerp(guiRect.xMin, guiRect.xMax, vp.x),
            Mathf.Lerp(guiRect.yMax, guiRect.yMin, vp.y));
        return true;
    }

    private static float DistPointToSeg(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float len2 = ab.sqrMagnitude;
        if (len2 < 1e-4f) return Vector2.Distance(p, a);
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
        return Vector2.Distance(p, a + ab * t);
    }

    private static void DrawLine(Vector2 a, Vector2 b, Color color, float width)
    {
        if (_lineTex == null)
        {
            _lineTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _lineTex.SetPixel(0, 0, Color.white);
            _lineTex.Apply();
        }
        Vector2 d = b - a;
        float len = d.magnitude;
        if (len < 0.5f) return;
        float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;

        Matrix4x4 prevMat = GUI.matrix;
        Color prevCol = GUI.color;
        GUI.color = color;
        GUIUtility.RotateAroundPivot(angle, a);
        GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, len, width), _lineTex);
        GUI.matrix = prevMat;
        GUI.color = prevCol;
    }
}
