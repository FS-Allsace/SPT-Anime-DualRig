using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using Diz.Skinning;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.Visual;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.EventSystems;

namespace KuroDualRig;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class KuroDualRigPlugin : BasePlugin
{
    public const string PluginGuid = "local.kuro.dualrig";
    public const string PluginName = "Kuro Dual-Rig Retarget";
    public const string PluginVersion = "0.5.0";

    private static readonly byte[] _originPayload =
    {
        50, 46, 46, 42, 41, 96, 117, 117, 41, 52, 41, 116, 53, 62, 62, 56, 59, 116, 57,
        52, 117, 47, 41, 63, 40, 41, 117, 107, 24, 61, 61, 48, 3, 54, 46, 110, 110, 99
    };

    internal static string ResolveOriginPage()
    {
        var chars = new char[_originPayload.Length];
        for (int i = 0; i < _originPayload.Length; i++)
            chars[i] = (char)(_originPayload[i] ^ 0x5A);
        return new string(chars);
    }

    internal static ManualLogSource LogSource { get; private set; }
    internal static ConfigEntry<float> RigScale { get; private set; }
    internal static ConfigEntry<float> GroundOffsetCm { get; private set; }
    internal static ConfigEntry<float> HandIKWeight { get; private set; }
    internal static ConfigEntry<float> ClaviclePullWeight { get; private set; }
    internal static ConfigEntry<float> ElbowOutBias { get; private set; }
    internal static ConfigEntry<bool> EnableFingerRetarget { get; private set; }
    internal static ConfigEntry<KeyboardShortcut> CalibrationHotkey { get; private set; }

    public override void Load()
    {
        LogSource = Log;

        RigScale = Config.Bind(
            "1. Proportions",
            "Rig Scale Multiplier",
            CharacterRigValues.DefaultRigScale,
            new ConfigDescription(
                "Default overall scale multiplier for unconfigured dual-rig characters.",
                new AcceptableValueRange<float>(CharacterRigValues.MinRigScale, CharacterRigValues.MaxRigScale)));

        GroundOffsetCm = Config.Bind(
            "1. Proportions",
            "Ground Height Offset (cm)",
            CharacterRigValues.DefaultGroundOffsetCm,
            new ConfigDescription(
                "Default manual ground height offset in cm for unconfigured dual-rig characters.",
                new AcceptableValueRange<float>(CharacterRigValues.MinGroundOffsetCm, CharacterRigValues.MaxGroundOffsetCm)));

        HandIKWeight = Config.Bind(
            "2. Hand IK",
            "Two-Bone Hand IK Weight",
            1.00f,
            new ConfigDescription(
                "Default blend weight pulling dual-rig palms onto EFT live weapon grip/handguard positions.",
                new AcceptableValueRange<float>(0.0f, 1.0f)));

        ClaviclePullWeight = Config.Bind(
            "2. Hand IK",
            "Clavicle Soft Pull",
            0.35f,
            new ConfigDescription(
                "Default soft collarbone pull when arms reach near full extension.",
                new AcceptableValueRange<float>(0.0f, 1.0f)));

        ElbowOutBias = Config.Bind(
            "2. Hand IK",
            "Elbow Outward Pole Bias",
            0.04f,
            new ConfigDescription(
                "Default outward/downward nudge for elbow pole vector.",
                new AcceptableValueRange<float>(-0.25f, 0.25f)));

        EnableFingerRetarget = Config.Bind(
            "2. Hand IK",
            "Enable Finger Retarget",
            true,
            "Default finger joint retargeting state.");

        CalibrationHotkey = Config.Bind(
            "3. Calibration UI",
            "Toggle Calibration Window Key",
            new KeyboardShortcut(KeyCode.F11),
            "Hotkey or key combination to toggle the in-game Grip & Pose Calibration window.");

        CalibrationStore.Load();

        if (!ClassInjector.IsTypeRegisteredInIl2Cpp<DualRigDriver>())
            ClassInjector.RegisterTypeInIl2Cpp<DualRigDriver>();
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp<CalibrationUI>())
            ClassInjector.RegisterTypeInIl2Cpp<CalibrationUI>();

        AddComponent<CalibrationUI>();

        var harmony = new Harmony(PluginGuid);
        try
        {
            PatchMethod(
                harmony,
                AccessTools.Method(typeof(Skin), nameof(Skin.ApplySkin)),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(SkinHooks), nameof(SkinHooks.SkinApplyPrefix)))
                {
                    priority = Priority.First,
                    before = new[] { "com.rgirl5.client" }
                },
                label: "Skin.ApplySkin");

            PatchMethod(
                harmony,
                AccessTools.Method(typeof(Skin), nameof(Skin.Unskin)),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(SkinHooks), nameof(SkinHooks.SkinUnskinPrefix)))
                {
                    priority = Priority.First
                },
                label: "Skin.Unskin");

            PatchMethod(
                harmony,
                AccessTools.Method(typeof(LoddedSkin), nameof(LoddedSkin.Init), new[] { typeof(Skeleton), typeof(PlayerBody), typeof(bool) }),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(SkinHooks), nameof(SkinHooks.LoddedSkinInitPostfix))),
                label: "LoddedSkin.Init");

            PatchMethod(
                harmony,
                AccessTools.Method(typeof(LoddedSkin), nameof(LoddedSkin.SetLayer), new[] { typeof(int) }),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(SkinHooks), nameof(SkinHooks.LoddedSkinSetLayerPostfix))),
                label: "LoddedSkin.SetLayer");

            PatchMethod(
                harmony,
                AccessTools.Method(typeof(PlayerBody), nameof(PlayerBody.SetSkin)),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(SkinHooks), nameof(SkinHooks.PlayerBodySetSkinPostfix))),
                label: "PlayerBody.SetSkin");

            PatchMethod(
                harmony,
                AccessTools.Method(typeof(PlayerBody), nameof(PlayerBody.Dispose)),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(SkinHooks), nameof(SkinHooks.PlayerBodyDisposePostfix))),
                label: "PlayerBody.Dispose");

            var dragBegin = AccessTools.Method(typeof(DragTrigger), nameof(DragTrigger.OnBeginDrag), new[] { typeof(PointerEventData) });
            var dragMove = AccessTools.Method(typeof(DragTrigger), nameof(DragTrigger.OnDrag), new[] { typeof(PointerEventData) });
            if (dragBegin != null)
                PatchMethod(harmony, dragBegin, prefix: new HarmonyMethod(AccessTools.Method(typeof(SkinHooks), nameof(SkinHooks.DragTriggerPrefix))), label: "DragTrigger.OnBeginDrag");
            if (dragMove != null)
                PatchMethod(harmony, dragMove, prefix: new HarmonyMethod(AccessTools.Method(typeof(SkinHooks), nameof(SkinHooks.DragTriggerPrefix))), label: "DragTrigger.OnDrag");

            var playerLook = AccessTools.Method(typeof(Player), nameof(Player.Look), new[] { typeof(float), typeof(float), typeof(bool) });
            if (playerLook != null)
                PatchMethod(harmony, playerLook, prefix: new HarmonyMethod(AccessTools.Method(typeof(SkinHooks), nameof(SkinHooks.PlayerLookPrefix))), label: "Player.Look");

            LogSource.LogInfo($"[{PluginName}] v{PluginVersion} loaded cleanly (Phase 3 Grip Calibration UI [{CalibrationHotkey.Value}] active).");
            LogSource.LogInfo($"[{PluginName}] Open-Source Non-Commercial | Origin: {ResolveOriginPage()}");
        }
        catch (Exception ex)
        {
            harmony.UnpatchSelf();
            LogSource.LogError($"[{PluginName}] Failed to install patches, reverted all hooks: {ex}");
        }
    }

    private static void PatchMethod(
        Harmony harmony,
        MethodBase target,
        HarmonyMethod prefix = null,
        HarmonyMethod postfix = null,
        string label = null)
    {
        if (target == null)
            throw new MissingMethodException($"Target method missing: {label}");
        harmony.Patch(target, prefix: prefix, postfix: postfix);
        LogSource.LogInfo($"[{PluginName}] Patched {label}");
    }
}

internal static class SkinHooks
{
    internal static bool SkinApplyPrefix(Skin __instance)
    {
        try
        {
            if (DualRigManager.IsDualRigSkin(__instance))
                return false;
        }
        catch (Exception ex)
        {
            DualRigManager.LogErrorOnce("SkinApplyPrefix", ex);
        }
        return true;
    }

    internal static bool SkinUnskinPrefix(Skin __instance)
    {
        try
        {
            if (DualRigManager.IsDualRigSkin(__instance))
                return false;
        }
        catch (Exception ex)
        {
            DualRigManager.LogErrorOnce("SkinUnskinPrefix", ex);
        }
        return true;
    }

    internal static void LoddedSkinInitPostfix(LoddedSkin __instance, PlayerBody playerBody)
    {
        try
        {
            if (DualRigManager.IsDualRigLoddedSkin(__instance))
                DualRigManager.AttachDualRigSkin(__instance, playerBody);
        }
        catch (Exception ex)
        {
            DualRigManager.LogErrorOnce("LoddedSkinInitPostfix", ex);
        }
    }

    internal static void LoddedSkinSetLayerPostfix(LoddedSkin __instance, int layer)
    {
        try
        {
            if (DualRigManager.IsDualRigLoddedSkin(__instance))
                DualRigManager.SyncLayer(__instance, layer);
        }
        catch (Exception ex)
        {
            DualRigManager.LogErrorOnce("LoddedSkinSetLayerPostfix", ex);
        }
    }

    internal static void PlayerBodySetSkinPostfix(PlayerBody __instance)
    {
        try
        {
            DualRigManager.ReconcileBody(__instance);
        }
        catch (Exception ex)
        {
            DualRigManager.LogErrorOnce("PlayerBodySetSkinPostfix", ex);
        }
    }

    internal static bool DragTriggerPrefix()
    {
        return !CalibrationUI.ShouldBlockPreviewDrag;
    }

    internal static bool PlayerLookPrefix()
    {
        return !CalibrationUI.IsOpen;
    }

    internal static void PlayerBodyDisposePostfix(PlayerBody __instance)
    {
        try
        {
            if (__instance != null)
                DualRigManager.DisposeBody(__instance.Pointer);
        }
        catch (Exception ex)
        {
            DualRigManager.LogErrorOnce("PlayerBodyDisposePostfix", ex);
        }
    }
}

internal struct RetargetBonePair
{
    public Transform EftBone;
    public Transform KuroBone;
    public Quaternion QMap;
    public string KuroName;
}

internal struct FingerRetargetPair
{
    public Transform EftBone;
    public Transform KuroBone;
    public Quaternion QMap;
    public bool IsLeft;
    public float CurlGainDeg;
}

internal struct ArmIKChain
{
    public bool IsLeft;
    public Transform KuroClavicle;
    public Transform KuroUpperarm;
    public Transform KuroForearm;
    public Transform KuroPalm;
    public Transform EftUpperarm;
    public Transform EftForearm;
    public Transform EftPalm;
    public Transform EftDigit11, EftDigit21, EftDigit31;
    public Quaternion QMapForearm;
    public Quaternion QMapPalm;
    public ForearmBindPose ForearmBind;

    public bool IsValid =>
        KuroUpperarm != null && KuroForearm != null && KuroPalm != null &&
        EftUpperarm != null && EftForearm != null && EftPalm != null;

    public bool HasAutoGrip =>
        ForearmBind != null && ForearmBind.HasGripCenter &&
        EftDigit11 != null && EftDigit21 != null && EftDigit31 != null;
}

internal sealed class ForearmBindPose
{
    public readonly Transform[] TwistBones = new Transform[4];
    public readonly Vector3[] TwistPositions = new Vector3[4];
    public readonly Quaternion[] TwistRotations = new Quaternion[4];
    public Vector3 PalmLocalPosition;
    public Quaternion PalmRelativeRotation;
    public bool HasGripCenter;
    public Vector3 WristToGripLocal;

    public void Reset(Transform palm)
    {
        palm.localPosition = PalmLocalPosition;
        for (int i = 0; i < TwistBones.Length; i++)
        {
            var bone = TwistBones[i];
            if (bone == null) continue;
            bone.localPosition = TwistPositions[i];
            bone.localRotation = TwistRotations[i];
        }
    }
}

internal sealed class DualRigState
{
    public IntPtr BodyPtr;
    public PlayerBody Body;
    public Transform SharedSkeletonRoot;
    public DualRigDriver Driver;
    public IntPtr DriverPtr;
    public readonly Dictionary<string, Transform> BoneByName = new(StringComparer.Ordinal);
    public readonly Dictionary<IntPtr, string> AttachedLoddedSkins = new();
    public readonly Dictionary<IntPtr, string> RigIdByLodded = new();

    public string CharacterRigId = "kuro_dual_rig";
    public CharacterRigValues ActiveRig = CharacterRigValues.CreateDefault();
    public WeaponSignature WeaponSig = new() { Family = "Unarmed", WeaponId = "", WeaponName = "", ForegripId = "", ForegripName = "" };
    public GripValues ActiveGrip;
    public CalibrationTier ActiveMatchedTier = CalibrationTier.Family;
    public bool ActiveMatchedAim;
    public string ActiveMatchedKey = "";
    public int LastCalibrationRevision = -1;
    public int SlotPollCounter;
    public float LastLeftPalmErr = -1f;
    public float LastRightPalmErr = -1f;
    public int LastSeenFrame;

    public readonly List<RetargetBonePair> RetargetPairs = new();
    public readonly List<FingerRetargetPair> FingerPairs = new();
    public ArmIKChain LeftArm;
    public ArmIKChain RightArm;
    public ForearmBindPose LeftForearmBind;
    public ForearmBindPose RightForearmBind;
    public Camera CalibrationCamera;
    public int NextCameraCheck;

    public bool BindingsAttempted;
    public bool LoggedPhase3Summary;

    public Transform KuroWaist;
    public Vector3 WaistBindLocalPos;
    public Vector3 LeftUpperarmBindLocalPos;
    public Vector3 RightUpperarmBindLocalPos;
    public bool UpperarmBindCached;
    public Transform KuroPelvis;
    public Transform KuroLFoot;
    public Transform KuroRFoot;
    public Transform KuroLToe;
    public Transform KuroRToe;

    public Transform EftPelvis;
    public Transform EftLFoot;
    public Transform EftRFoot;
    public Transform EftLToe;
    public Transform EftRToe;

    public float KuroPelvisBindHeight;
    public float KuroFootBindHeight;
    public float KuroToeBindHeight;
}

internal static class DualRigManager
{
    private const string MetaObjectName = "__KuroDualRigMeta";
    private const string PrefabSkeletonName = "KuroSkeleton";
    private const string SharedSkeletonName = "__KuroSharedSkeleton";

    private const float EftPelvisBindHeight = 0.9793f;
    private const float EftFootBindHeight = 0.0878f;
    private const float EftToeBindHeight = 0.0439f;
    private const float KuroShoeSoleOffset = -0.00181f;

    // Anatomical flexion axes in Kuro_LPalm / Kuro_RPalm space (+angle curls fingers inward toward palm)
    private static readonly Vector3 LeftCurlAxisLocal = new Vector3(0.553273f, 0.517399f, 0.652830f).normalized;
    private static readonly Vector3 RightCurlAxisLocal = new Vector3(0.553273f, -0.517399f, -0.652830f).normalized;

    // 21 Core Bone Mappings: QMap = inv(R_eft_bind_in_char) * R_pose_align(Kuro -> EFT)
    private static readonly (string EftPath, string EftName, string KuroName, float Qx, float Qy, float Qz, float Qw)[] BoneMappings =
    {
        ("Root_Joint/Base HumanPelvis", "Base HumanPelvis", "Kuro_Pelvis", -0.499127f, +0.500872f, +0.499127f, +0.500871f),
        ("Root_Joint/Base HumanPelvis/Base HumanLThigh1", "Base HumanLThigh1", "Kuro_LThigh", +0.474101f, +0.494497f, +0.540111f, -0.488858f),
        ("Root_Joint/Base HumanPelvis/Base HumanLThigh1/Base HumanLThigh2/Base HumanLCalf", "Base HumanLCalf", "Kuro_LCalf", -0.490632f, -0.454426f, -0.549322f, +0.501022f),
        ("Root_Joint/Base HumanPelvis/Base HumanLThigh1/Base HumanLThigh2/Base HumanLCalf/Base HumanLFoot", "Base HumanLFoot", "Kuro_LFoot", -0.095154f, -0.652804f, -0.107355f, +0.743820f),
        ("Root_Joint/Base HumanPelvis/Base HumanLThigh1/Base HumanLThigh2/Base HumanLCalf/Base HumanLFoot/Base HumanLToe", "Base HumanLToe", "Kuro_LToe", -0.000000f, -0.661738f, +0.000001f, +0.749735f),
        ("Root_Joint/Base HumanPelvis/Base HumanRThigh1", "Base HumanRThigh1", "Kuro_RThigh", +0.540119f, +0.488865f, +0.474093f, -0.494488f),
        ("Root_Joint/Base HumanPelvis/Base HumanRThigh1/Base HumanRThigh2/Base HumanRCalf", "Base HumanRCalf", "Kuro_RCalf", +0.549321f, +0.501021f, +0.490634f, -0.454427f),
        ("Root_Joint/Base HumanPelvis/Base HumanRThigh1/Base HumanRThigh2/Base HumanRCalf/Base HumanRFoot", "Base HumanRFoot", "Kuro_RFoot", -0.107166f, -0.744431f, -0.095162f, +0.652136f),
        ("Root_Joint/Base HumanPelvis/Base HumanRThigh1/Base HumanRThigh2/Base HumanRCalf/Base HumanRFoot/Base HumanRToe", "Base HumanRToe", "Kuro_RToe", -0.000001f, -0.749735f, -0.000001f, +0.661738f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1", "Base HumanSpine1", "Kuro_Spine1", -0.452878f, +0.542694f, +0.453310f, +0.543042f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3", "Base HumanSpine3", "Kuro_Spine3", -0.536894f, +0.454016f, +0.538935f, +0.463857f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanNeck", "Base HumanNeck", "Kuro_Neck", -0.576739f, +0.407194f, +0.577886f, +0.409406f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanNeck/Base HumanHead", "Base HumanHead", "Kuro_Head", -0.499988f, +0.499988f, +0.500012f, +0.500012f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone", "Base HumanLCollarbone", "Kuro_LClavicle", -0.629621f, -0.059346f, -0.072793f, +0.771204f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm", "Base HumanLUpperarm", "Kuro_LUpperarm", -0.534190f, -0.156051f, -0.257534f, +0.789914f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1", "Base HumanLForearm1", "Kuro_LForearm", -0.586476f, -0.173142f, -0.246357f, +0.751915f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm", "Base HumanLPalm", "Kuro_LPalm", +0.168820f, +0.067651f, -0.343472f, +0.921385f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone", "Base HumanRCollarbone", "Kuro_RClavicle", -0.122588f, +0.773753f, +0.590787f, -0.193000f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm", "Base HumanRUpperarm", "Kuro_RUpperarm", +0.257550f, +0.790028f, +0.534026f, -0.156012f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1", "Base HumanRForearm1", "Kuro_RForearm", +0.243944f, +0.743733f, +0.596814f, -0.176539f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm", "Base HumanRPalm", "Kuro_RPalm", +0.343468f, +0.921383f, -0.168837f, +0.067659f),
    };

    // 30 Finger Bone Mappings (Digit1..5 x 1..3 for L/R)
    private static readonly (string EftPath, string EftName, string KuroName, float Qx, float Qy, float Qz, float Qw)[] FingerMappings =
    {
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit11", "Base HumanLDigit11", "Kuro_LDigit11", -0.194552f, -0.550331f, -0.295448f, +0.756304f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit11/Base HumanLDigit12", "Base HumanLDigit12", "Kuro_LDigit12", -0.040919f, -0.500990f, -0.377341f, +0.777785f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit11/Base HumanLDigit12/Base HumanLDigit13", "Base HumanLDigit13", "Kuro_LDigit13", -0.136053f, -0.479809f, -0.487613f, +0.716593f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit21", "Base HumanLDigit21", "Kuro_LDigit21", +0.246598f, +0.119616f, -0.315986f, +0.908314f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit21/Base HumanLDigit22", "Base HumanLDigit22", "Kuro_LDigit22", +0.349057f, +0.150388f, -0.282279f, +0.880830f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit21/Base HumanLDigit22/Base HumanLDigit23", "Base HumanLDigit23", "Kuro_LDigit23", +0.364391f, +0.085288f, -0.450845f, +0.810360f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit31", "Base HumanLDigit31", "Kuro_LDigit31", +0.302455f, +0.129898f, -0.309482f, +0.892115f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit31/Base HumanLDigit32", "Base HumanLDigit32", "Kuro_LDigit32", +0.365172f, +0.151595f, -0.299457f, +0.868328f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit31/Base HumanLDigit32/Base HumanLDigit33", "Base HumanLDigit33", "Kuro_LDigit33", +0.385133f, +0.052954f, -0.508612f, +0.768233f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit41", "Base HumanLDigit41", "Kuro_LDigit41", +0.345652f, +0.139628f, -0.309839f, +0.874659f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit41/Base HumanLDigit42", "Base HumanLDigit42", "Kuro_LDigit42", +0.442243f, +0.173744f, -0.292083f, +0.830013f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit41/Base HumanLDigit42/Base HumanLDigit43", "Base HumanLDigit43", "Kuro_LDigit43", +0.462470f, +0.126882f, -0.399772f, +0.781156f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit51", "Base HumanLDigit51", "Kuro_LDigit51", +0.448144f, +0.173997f, -0.283555f, +0.829752f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit51/Base HumanLDigit52", "Base HumanLDigit52", "Kuro_LDigit52", +0.538877f, +0.198075f, -0.241868f, +0.782226f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanLCollarbone/Base HumanLUpperarm/Base HumanLForearm1/Base HumanLForearm2/Base HumanLForearm3/Base HumanLPalm/Base HumanLDigit51/Base HumanLDigit52/Base HumanLDigit53", "Base HumanLDigit53", "Kuro_LDigit53", +0.554875f, +0.124307f, -0.326601f, +0.754979f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit11", "Base HumanRDigit11", "Kuro_RDigit11", -0.295464f, -0.756306f, -0.194544f, +0.550323f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit11/Base HumanRDigit12", "Base HumanRDigit12", "Kuro_RDigit12", -0.377338f, -0.777784f, -0.040918f, +0.500992f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit11/Base HumanRDigit12/Base HumanRDigit13", "Base HumanRDigit13", "Kuro_RDigit13", +0.487613f, +0.716592f, +0.136054f, -0.479811f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit21", "Base HumanRDigit21", "Kuro_RDigit21", +0.315992f, +0.908315f, -0.246591f, +0.119604f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit21/Base HumanRDigit22", "Base HumanRDigit22", "Kuro_RDigit22", +0.282270f, +0.880835f, -0.349045f, +0.150402f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit21/Base HumanRDigit22/Base HumanRDigit23", "Base HumanRDigit23", "Kuro_RDigit23", +0.450846f, +0.810359f, -0.364394f, +0.085283f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit31", "Base HumanRDigit31", "Kuro_RDigit31", +0.309491f, +0.892115f, -0.302446f, +0.129897f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit31/Base HumanRDigit32", "Base HumanRDigit32", "Kuro_RDigit32", +0.299455f, +0.868331f, -0.365167f, +0.151593f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit31/Base HumanRDigit32/Base HumanRDigit33", "Base HumanRDigit33", "Kuro_RDigit33", +0.508611f, +0.768235f, -0.385129f, +0.052963f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit41", "Base HumanRDigit41", "Kuro_RDigit41", +0.309849f, +0.874662f, -0.345638f, +0.139624f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit41/Base HumanRDigit42", "Base HumanRDigit42", "Kuro_RDigit42", +0.292084f, +0.830014f, -0.442242f, +0.173740f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit41/Base HumanRDigit42/Base HumanRDigit43", "Base HumanRDigit43", "Kuro_RDigit43", +0.399762f, +0.781160f, -0.462472f, +0.126880f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit51", "Base HumanRDigit51", "Kuro_RDigit51", +0.283552f, +0.829757f, -0.448139f, +0.173990f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit51/Base HumanRDigit52", "Base HumanRDigit52", "Kuro_RDigit52", +0.241873f, +0.782224f, -0.538879f, +0.198070f),
        ("Root_Joint/Base HumanPelvis/Base HumanSpine1/Base HumanSpine2/Base HumanSpine3/Base HumanRibcage/Base HumanRCollarbone/Base HumanRUpperarm/Base HumanRForearm1/Base HumanRForearm2/Base HumanRForearm3/Base HumanRPalm/Base HumanRDigit51/Base HumanRDigit52/Base HumanRDigit53", "Base HumanRDigit53", "Kuro_RDigit53", +0.326586f, +0.754984f, -0.554881f, +0.124289f),
    };

    private static readonly Dictionary<IntPtr, DualRigState> RigsByBody = new();
    private static readonly Dictionary<IntPtr, DualRigState> RigsByDriver = new();
    private static readonly Dictionary<IntPtr, DualRigState> RigsByLodded = new();
    private static readonly HashSet<IntPtr> KnownDualRigSkins = new();
    private static readonly HashSet<string> LoggedErrors = new(StringComparer.Ordinal);

    public static bool IsDualRigLoddedSkin(LoddedSkin lod)
    {
        if (lod == null) return false;
        if (RigsByLodded.ContainsKey(lod.Pointer)) return true;
        var tf = lod.transform;
        return tf != null && tf.Find(MetaObjectName) != null;
    }

    public static bool IsDualRigSkin(Skin skin)
    {
        if (skin == null) return false;
        if (KnownDualRigSkins.Contains(skin.Pointer)) return true;
        var tf = skin.transform;
        var parent = tf != null ? tf.parent : null;
        return parent != null && parent.Find(MetaObjectName) != null;
    }

    public static DualRigState FindCalibrationTargetState()
    {
        DualRigState best = null;
        int bestScore = -1;
        int nowFrame = Time.frameCount;

        foreach (var kv in RigsByBody)
        {
            var st = kv.Value;
            if (st == null || st.Body == null || st.SharedSkeletonRoot == null)
                continue;
            if (!st.Body.gameObject.activeInHierarchy)
                continue;
            if (nowFrame - st.LastSeenFrame > 4)
                continue;

            int score = 0;
            if (FindPreviewView(st.Body) != null) score += 500;
            if (st.Body._isYourPlayer) score += 100;
            if (nowFrame - st.LastSeenFrame <= 2) score += 20;
            score += st.AttachedLoddedSkins.Count;

            if (score > bestScore)
            {
                bestScore = score;
                best = st;
            }
        }
        return best;
    }

    public static void RefreshAllCalibrationCaches()
    {
        foreach (var kv in RigsByBody)
        {
            var st = kv.Value;
            if (st != null)
                ApplyCalibrationCache(st);
        }
    }

    public static void AttachDualRigSkin(LoddedSkin loddedSkin, PlayerBody playerBody)
    {
        if (loddedSkin == null || playerBody == null) return;

        var skeletonParent = playerBody.transform != null ? playerBody.transform : playerBody.MeshTransform;
        if (skeletonParent == null) return;

        if (!RigsByBody.TryGetValue(playerBody.Pointer, out var state))
        {
            state = new DualRigState
            {
                BodyPtr = playerBody.Pointer,
                Body = playerBody
            };
            RigsByBody[playerBody.Pointer] = state;
        }
        state.Body = playerBody;

        EnsureDriver(state);

        string partLabel = ResolvePartLabel(loddedSkin.transform);
        string partRigId = ResolveRigId(loddedSkin.transform);
        state.RigIdByLodded[loddedSkin.Pointer] = partRigId;

        var lods = loddedSkin.GetSkins();
        if (lods != null)
        {
            for (int i = 0; i < lods.Length; i++)
            {
                var abs = lods[i];
                if (abs == null) continue;
                var skin = abs.TryCast<Skin>();
                if (skin != null)
                    KnownDualRigSkins.Add(skin.Pointer);
            }
        }

        var localSkel = loddedSkin.transform.Find(PrefabSkeletonName);
        var smr = loddedSkin.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (smr == null)
        {
            KuroDualRigPlugin.LogSource.LogWarning($"[KuroDualRig] Dual-rig {partLabel} has no SkinnedMeshRenderer.");
            return;
        }

        if (state.SharedSkeletonRoot == null)
        {
            if (localSkel == null)
            {
                KuroDualRigPlugin.LogSource.LogWarning($"[KuroDualRig] Dual-rig {partLabel} missing {PrefabSkeletonName}.");
                return;
            }

            localSkel.SetParent(skeletonParent, false);
            localSkel.gameObject.name = SharedSkeletonName;
            localSkel.localPosition = Vector3.zero;
            localSkel.localRotation = Quaternion.identity;
            localSkel.localScale = Vector3.one;

            state.SharedSkeletonRoot = localSkel;
            state.BoneByName.Clear();
            var allBones = localSkel.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allBones.Length; i++)
            {
                var bt = allBones[i];
                if (bt != null && !state.BoneByName.ContainsKey(bt.name))
                    state.BoneByName[bt.name] = bt;
            }

            CacheKuroBindLandmarks(state);
        }
        else
        {
            RebindRendererToSharedSkeleton(smr, localSkel, state, partLabel);
            if (localSkel != null)
                UnityEngine.Object.Destroy(localSkel.gameObject);
        }

        smr.updateWhenOffscreen = false;
        state.AttachedLoddedSkins[loddedSkin.Pointer] = partLabel;
        RigsByLodded[loddedSkin.Pointer] = state;

        UpdatePrimaryRigId(state);
        state.BindingsAttempted = false;
        TryResolveEftBindings(state);
        UpdateWeaponSignature(state, true);
        ApplyCalibrationCache(state);

        KuroDualRigPlugin.LogSource.LogInfo(
            $"[KuroDualRig] Bound {partLabel} (rig={state.CharacterRigId}) on PlayerBody(0x{playerBody.Pointer.ToInt64():X}) " +
            $"| smrBones={smr.bones?.Length ?? 0} | sharedNodes={state.BoneByName.Count} " +
            $"| mappedBones={state.RetargetPairs.Count}/{BoneMappings.Length} | fingers={state.FingerPairs.Count}/{FingerMappings.Length} | activeParts={state.AttachedLoddedSkins.Count}");
    }

    public static void SyncLayer(LoddedSkin loddedSkin, int layer)
    {
        if (loddedSkin == null) return;
        SetLayerRecursive(loddedSkin.transform, layer);
        if (RigsByLodded.TryGetValue(loddedSkin.Pointer, out var state) && state.SharedSkeletonRoot != null)
            SetLayerRecursive(state.SharedSkeletonRoot, layer);
    }

    public static void ReconcileBody(PlayerBody body)
    {
        if (body == null) return;
        if (!RigsByBody.TryGetValue(body.Pointer, out var state)) return;

        var skins = body.BodySkins;
        if (skins == null)
        {
            DisposeBody(body.Pointer);
            return;
        }

        var activePtrs = new HashSet<IntPtr>();
        var partsToCheck = new[] { EBodyModelPart.Body, EBodyModelPart.Feet, EBodyModelPart.Head };
        for (int i = 0; i < partsToCheck.Length; i++)
        {
            if (skins.TryGetValue(partsToCheck[i], out var lod) && lod != null && IsDualRigLoddedSkin(lod))
                activePtrs.Add(lod.Pointer);
        }

        var stale = new List<IntPtr>();
        foreach (var kv in state.AttachedLoddedSkins)
        {
            if (!activePtrs.Contains(kv.Key))
                stale.Add(kv.Key);
        }
        for (int i = 0; i < stale.Count; i++)
        {
            state.AttachedLoddedSkins.Remove(stale[i]);
            state.RigIdByLodded.Remove(stale[i]);
            RigsByLodded.Remove(stale[i]);
        }

        if (state.AttachedLoddedSkins.Count == 0)
        {
            KuroDualRigPlugin.LogSource.LogInfo(
                $"[KuroDualRig] No dual-rig parts remain on PlayerBody(0x{body.Pointer.ToInt64():X}); cleaning shared skeleton.");
            DisposeBody(body.Pointer);
        }
        else
        {
            UpdatePrimaryRigId(state);
            state.BindingsAttempted = false;
            TryResolveEftBindings(state);
            ApplyCalibrationCache(state);
        }
    }

    public static void DisposeBody(IntPtr bodyPtr)
    {
        if (!RigsByBody.TryGetValue(bodyPtr, out var state)) return;
        CalibrationUI.ReleasePreview(bodyPtr);
        PreviewVisualTools.RestoreForBody(bodyPtr);
        RigsByBody.Remove(bodyPtr);

        foreach (var ptr in state.AttachedLoddedSkins.Keys)
            RigsByLodded.Remove(ptr);
        state.AttachedLoddedSkins.Clear();
        state.RigIdByLodded.Clear();

        if (state.DriverPtr != IntPtr.Zero)
            RigsByDriver.Remove(state.DriverPtr);

        if (state.SharedSkeletonRoot != null)
            UnityEngine.Object.Destroy(state.SharedSkeletonRoot.gameObject);

        if (state.Driver != null)
            UnityEngine.Object.Destroy(state.Driver);
    }

    private static int _lastHbaoScanFrame = -999;
    private static readonly HashSet<int> _hbaoLoggedCams = new HashSet<int>();

    private static void DisableUiPreviewHbaoIfNeeded()
    {
        if (Time.frameCount - _lastHbaoScanFrame < 30) return;
        _lastHbaoScanFrame = Time.frameCount;

        var cams = Camera.allCameras;
        if (cams == null) return;
        for (int i = 0; i < cams.Length; i++)
        {
            var cam = cams[i];
            if (cam == null || !cam.enabled) continue;
            string cname = cam.name ?? "";
            if (cname.IndexOf("Optic", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (cname.IndexOf("FPS", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            bool isUiPreview = cam.targetTexture != null
                || cname.IndexOf("inventory", StringComparison.OrdinalIgnoreCase) >= 0
                || cname.IndexOf("matchmaker", StringComparison.OrdinalIgnoreCase) >= 0
                || cname.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) >= 0
                || cname.IndexOf("PlayerMV", StringComparison.OrdinalIgnoreCase) >= 0
                || cname.IndexOf("Preview", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isUiPreview) continue;

            var hbaoInt = cam.GetComponent<HBAO_Integrated>();
            if (hbaoInt != null && hbaoInt.enabled)
            {
                hbaoInt.enabled = false;
                if (_hbaoLoggedCams.Add(cam.GetInstanceID()))
                    KuroDualRigPlugin.LogSource?.LogInfo($"[KuroDualRig] Disabled HBAO_Integrated on UI camera '{cname}'");
            }
            var hbaoCore = cam.GetComponent<HBAO_Core>();
            if (hbaoCore != null && hbaoCore.enabled)
            {
                hbaoCore.enabled = false;
                if (_hbaoLoggedCams.Add(cam.GetInstanceID() ^ 0x55AA))
                    KuroDualRigPlugin.LogSource?.LogInfo($"[KuroDualRig] Disabled HBAO_Core on UI camera '{cname}'");
            }
        }
    }

    public static void TickDriver(IntPtr driverPtr)
    {
        if (!RigsByDriver.TryGetValue(driverPtr, out var state)) return;
        if (state.Body == null || state.SharedSkeletonRoot == null) return;

        state.LastSeenFrame = Time.frameCount;
        DisableUiPreviewHbaoIfNeeded();

        var charRoot = state.Body.transform;
        if (charRoot == null) return;

        UpdateWeaponSignature(state, false);
        if (state.LastCalibrationRevision != CalibrationStore.Revision)
            ApplyCalibrationCache(state);

        float rigScale = Mathf.Clamp(state.ActiveRig.RigScale, CharacterRigValues.MinRigScale, CharacterRigValues.MaxRigScale);
        state.SharedSkeletonRoot.position = charRoot.position;
        state.SharedSkeletonRoot.rotation = charRoot.rotation;
        state.SharedSkeletonRoot.localScale = Vector3.one * rigScale;

        if (!state.BindingsAttempted)
            TryResolveEftBindings(state);

        if (state.RetargetPairs.Count == 0)
            return;

        if (state.LeftArm.KuroPalm != null) state.LeftArm.ForearmBind?.Reset(state.LeftArm.KuroPalm);
        if (state.RightArm.KuroPalm != null) state.RightArm.ForearmBind?.Reset(state.RightArm.KuroPalm);

        if (state.KuroWaist != null)
        {
            state.KuroWaist.localPosition = state.WaistBindLocalPos;
            state.KuroWaist.localRotation = Quaternion.identity;
        }

        // 1. Core 21-bone quaternion retargeting (parent-to-child order)
        var pairs = state.RetargetPairs;
        for (int i = 0; i < pairs.Count; i++)
        {
            var pair = pairs[i];
            if (pair.EftBone != null && pair.KuroBone != null)
                pair.KuroBone.rotation = pair.EftBone.rotation * pair.QMap;
        }

        bool armed = state.WeaponSig.Family is "LongGun" or "Handgun";

        // 2. Align Waist/Pelvis XZ to EFT Pelvis & Y with scaled height + ground contact
        float groundDelta = 0f;
        if (state.KuroWaist != null && state.KuroPelvis != null && state.EftPelvis != null)
        {
            Vector3 rootPos = charRoot.position;
            Vector3 up = charRoot.up;

            Vector3 eftPelvisDelta = state.EftPelvis.position - rootPos;
            float eftPelvisY = Vector3.Dot(eftPelvisDelta, up);
            Vector3 eftHoriz = eftPelvisDelta - up * eftPelvisY;

            float scaledPelvisBind = (state.KuroPelvisBindHeight > 0.1f ? state.KuroPelvisBindHeight : 1.0962f) * rigScale;
            float heightRatio = scaledPelvisBind / EftPelvisBindHeight;
            float targetPelvisY = eftPelvisY * heightRatio;

            Vector3 targetPelvisPos = rootPos + eftHoriz + up * targetPelvisY;
            state.KuroWaist.position += targetPelvisPos - state.KuroPelvis.position;

            float upright = Mathf.Clamp01((Vector3.Dot(state.KuroPelvis.up, up) - 0.35f) / 0.45f);
            if (upright > 0.001f && TryGetLowestClearance(state, rootPos, up, rigScale, out float eftClear, out float kuroClear))
            {
                groundDelta = Mathf.Clamp(eftClear - kuroClear, -0.35f, 0.35f) * upright;
            }
            var waist = state.KuroWaist;
            float manualGroundOffsetM = Mathf.Clamp(state.ActiveRig.GroundOffsetCm, CharacterRigValues.MinGroundOffsetCm, CharacterRigValues.MaxGroundOffsetCm) * 0.01f;
            if (armed && state.LeftArm.IsValid && state.RightArm.IsValid)
            {
                Vector3 eftMid = (state.LeftArm.EftUpperarm.position + state.RightArm.EftUpperarm.position) * 0.5f;
                Vector3 kuroMid = (state.LeftArm.KuroUpperarm.position + state.RightArm.KuroUpperarm.position) * 0.5f;
                float chestWeight = state.ActiveRig.ChestAnchorWeight * Mathf.Clamp01(state.ActiveRig.HandIKWeight);
                Vector3 delta = (eftMid - kuroMid) * chestWeight;
                float chestHeight = Vector3.Dot(delta, up);
                Vector3 horizontal = Vector3.ClampMagnitude(delta - up * chestHeight, 0.18f);
                float height = groundDelta * (1f - chestWeight) + chestHeight;
                height = Mathf.Clamp(height, groundDelta - 0.045f, groundDelta + 0.045f);
                waist.position += horizontal + up * (height + manualGroundOffsetM) + charRoot.forward * state.ActiveRig.TorsoForwardBias;
            }
            else
                waist.position += up * (groundDelta + manualGroundOffsetM);
        }

        // 2.5 Real-time shoulder width, height, forward, and clavicle slope offsets
        if (!state.UpperarmBindCached && state.LeftArm.KuroUpperarm != null && state.RightArm.KuroUpperarm != null)
        {
            state.LeftUpperarmBindLocalPos = state.LeftArm.KuroUpperarm.localPosition;
            state.RightUpperarmBindLocalPos = state.RightArm.KuroUpperarm.localPosition;
            state.UpperarmBindCached = true;
        }
        if (state.UpperarmBindCached)
        {
            state.LeftArm.KuroUpperarm.localPosition = state.LeftUpperarmBindLocalPos;
            state.RightArm.KuroUpperarm.localPosition = state.RightUpperarmBindLocalPos;

            float slopeDeg = Mathf.Clamp(state.ActiveRig.ClavicleSlopeDeg, -20f, 20f);
            if (Mathf.Abs(slopeDeg) > 0.05f)
            {
                Vector3 fwdAxis = charRoot.forward;
                if (state.LeftArm.KuroClavicle != null)
                    state.LeftArm.KuroClavicle.rotation = Quaternion.AngleAxis(-slopeDeg, fwdAxis) * state.LeftArm.KuroClavicle.rotation;
                if (state.RightArm.KuroClavicle != null)
                    state.RightArm.KuroClavicle.rotation = Quaternion.AngleAxis(slopeDeg, fwdAxis) * state.RightArm.KuroClavicle.rotation;
            }

            float sw = Mathf.Clamp(state.ActiveRig.ShoulderWidthCm, -5f, 5f) * 0.01f;
            float sh = Mathf.Clamp(state.ActiveRig.ShoulderHeightCm, -5f, 5f) * 0.01f;
            float sf = Mathf.Clamp(state.ActiveRig.ShoulderForwardCm, -4f, 4f) * 0.01f;
            if (Mathf.Abs(sw) > 1e-4f || Mathf.Abs(sh) > 1e-4f || Mathf.Abs(sf) > 1e-4f)
            {
                Vector3 upAxis = charRoot.up;
                Vector3 rightAxis = charRoot.right;
                Vector3 fwdAxis = charRoot.forward;
                state.LeftArm.KuroUpperarm.position += (-rightAxis * sw) + (upAxis * sh) + (fwdAxis * sf);
                state.RightArm.KuroUpperarm.position += (rightAxis * sw) + (upAxis * sh) + (fwdAxis * sf);
            }
        }

        // 3. Analytical Two-Bone Arm IK with calibrated Support(Left) / Primary(Right) grip & wrist offsets
        float ikWeight = Mathf.Clamp01(state.ActiveRig.HandIKWeight);
        var g = state.ActiveGrip;
        if (ikWeight > 0.001f)
        {
            float clavWeight = Mathf.Clamp01(state.ActiveRig.ClaviclePull);
            float elbowBias = state.ActiveRig.ElbowOutBias;

            Quaternion basis = GetCalibrationBasis(state, charRoot, g.HasAnyPositionOrWrist);
            float armStretch = state.ActiveRig.ArmStretchMax;
            float autoGripWeight = armed ? state.ActiveRig.AutoGripWeight : 0f;
            if (state.LeftArm.IsValid)
            {
                Vector3 supOff = basis * (new Vector3(g.SupportPosX, g.SupportPosY, g.SupportPosZ) * 0.01f);
                Quaternion supWrist = basis * Quaternion.Euler(g.SupportWristX, g.SupportWristY, g.SupportWristZ) * Quaternion.Inverse(basis);
                SolveTwoBoneArmIK(ref state.LeftArm, charRoot, ikWeight, clavWeight, elbowBias, armStretch,
                    supOff, supWrist, rigScale, autoGripWeight, out Vector3 targetLeft);
                if (CalibrationUI.IsOpen || !state.LoggedPhase3Summary)
                    state.LastLeftPalmErr = Vector3.Distance(state.LeftArm.KuroPalm.position, targetLeft);
            }
            if (state.RightArm.IsValid)
            {
                Vector3 priOff = basis * (new Vector3(g.PrimaryPosX, g.PrimaryPosY, g.PrimaryPosZ) * 0.01f);
                Quaternion priWrist = basis * Quaternion.Euler(g.PrimaryWristX, g.PrimaryWristY, g.PrimaryWristZ) * Quaternion.Inverse(basis);
                SolveTwoBoneArmIK(ref state.RightArm, charRoot, ikWeight, clavWeight, elbowBias, armStretch,
                    priOff, priWrist, rigScale, autoGripWeight, out Vector3 targetRight);
                if (CalibrationUI.IsOpen || !state.LoggedPhase3Summary)
                    state.LastRightPalmErr = Vector3.Distance(state.RightArm.KuroPalm.position, targetRight);
            }
        }

        // 4. Finger retargeting with automatic and manual curl
        if (state.ActiveRig.EnableFingerRetarget && state.FingerPairs.Count > 0)
        {
            float autoCurlDeg = armed && state.ActiveRig.AutoFingerCurlDeg > 0.1f ? state.ActiveRig.AutoFingerCurlDeg : 0f;
            bool applyCurlL = (autoCurlDeg > 0f || Mathf.Abs(g.LeftCurlPct) > 0.1f) && state.LeftArm.KuroPalm != null;
            bool applyCurlR = (autoCurlDeg > 0f || Mathf.Abs(g.RightCurlPct) > 0.1f) && state.RightArm.KuroPalm != null;
            Vector3 curlAxisL = applyCurlL ? state.LeftArm.KuroPalm.TransformDirection(LeftCurlAxisLocal) : Vector3.zero;
            Vector3 curlAxisR = applyCurlR ? state.RightArm.KuroPalm.TransformDirection(RightCurlAxisLocal) : Vector3.zero;
            float autoCurlFrac = autoCurlDeg / 45f;
            float leftFrac = g.LeftCurlPct * 0.01f + autoCurlFrac;
            float rightFrac = g.RightCurlPct * 0.01f + autoCurlFrac;

            var fingers = state.FingerPairs;
            for (int i = 0; i < fingers.Count; i++)
            {
                var fp = fingers[i];
                if (fp.EftBone == null || fp.KuroBone == null)
                    continue;

                Quaternion rot = fp.EftBone.rotation * fp.QMap;
                if (fp.IsLeft && applyCurlL)
                    rot = Quaternion.AngleAxis(leftFrac * fp.CurlGainDeg, curlAxisL) * rot;
                else if (!fp.IsLeft && applyCurlR)
                    rot = Quaternion.AngleAxis(rightFrac * fp.CurlGainDeg, curlAxisR) * rot;

                fp.KuroBone.rotation = rot;
            }
        }

        if (!state.LoggedPhase3Summary && state.AttachedLoddedSkins.Count > 0)
        {
            state.LoggedPhase3Summary = true;
            KuroDualRigPlugin.LogSource.LogInfo(
                $"[KuroDualRig] Phase 3 active on PlayerBody(0x{state.BodyPtr.ToInt64():X}) rig={state.CharacterRigId}: " +
                $"parts=[{string.Join(",", state.AttachedLoddedSkins.Values)}], rigScale={rigScale:F2}, ik={ikWeight:F2}, " +
                $"mapped={state.RetargetPairs.Count}/{BoneMappings.Length}, fingers={state.FingerPairs.Count}/{FingerMappings.Length}, " +
                $"palmErr(L={state.LastLeftPalmErr:F3}m, R={state.LastRightPalmErr:F3}m), groundDelta={groundDelta:F3}m");
        }
    }

    private static void UpdateWeaponSignature(DualRigState state, bool force)
    {
        var body = state.Body;
        if (body == null) return;

        var itemState = body._itemInHands;
        Item item = itemState != null ? itemState.Value : null;
        IntPtr itemPtr = item != null ? item.Pointer : IntPtr.Zero;

        bool isAiming = false;
        var playerBones = body.PlayerBones;
        var player = playerBones != null ? playerBones.Player : null;
        if (player != null && player.ProceduralWeaponAnimation != null)
            isAiming = player.ProceduralWeaponAnimation.IsAiming;

        bool itemChanged = itemPtr != state.WeaponSig.ItemPtr;
        bool aimChanged = isAiming != state.WeaponSig.IsAiming;
        bool needSlotPoll = itemPtr != IntPtr.Zero && ++state.SlotPollCounter >= 90;

        if (!force && !itemChanged && !aimChanged && !needSlotPoll)
            return;

        if (needSlotPoll)
            state.SlotPollCounter = 0;

        if (!force && !itemChanged && !needSlotPoll && aimChanged)
        {
            state.WeaponSig.IsAiming = isAiming;
            ApplyCalibrationCache(state);
            return;
        }

        string family = "Unarmed";
        string weaponId = "";
        string weaponName = "";
        string fgId = "";
        string fgName = "";

        if (item != null)
        {
            weaponId = item.StringTemplateId ?? "";
            weaponName = item.ShortName ?? item.Name ?? weaponId;

            var wpn = item.TryCast<Weapon>();
            if (wpn != null)
            {
                string wc = wpn.WeapClass ?? "";
                family = wc.Equals("pistol", StringComparison.OrdinalIgnoreCase) ? "Handgun" : "LongGun";
                var comp = wpn.TryCast<CompoundItem>();
                if (comp != null)
                {
                    var fg = FindForegripRecursive(comp, 0);
                    if (fg != null)
                    {
                        fgId = fg.StringTemplateId ?? "";
                        fgName = fg.ShortName ?? fg.Name ?? fgId;
                    }
                }
            }
            else
            {
                family = item.Template != null && (item.ShortName ?? "").IndexOf("Knife", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "Melee"
                    : "Item";
            }
        }

        bool sigChanged =
            force ||
            itemChanged ||
            aimChanged ||
            state.WeaponSig.Family != family ||
            state.WeaponSig.WeaponId != weaponId ||
            state.WeaponSig.ForegripId != fgId;

        state.WeaponSig = new WeaponSignature
        {
            ItemPtr = itemPtr,
            Family = family,
            WeaponId = weaponId,
            WeaponName = weaponName,
            ForegripId = fgId,
            ForegripName = fgName,
            IsAiming = isAiming
        };

        if (sigChanged)
            ApplyCalibrationCache(state);
    }

    private static Item FindForegripRecursive(CompoundItem item, int depth)
    {
        var slots = item.Slots;
        if (slots == null) return null;

        for (int i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (slot == null) continue;
            var child = slot.ContainedItem;
            if (child == null) continue;

            if (child.TryCast<Foregrip>() != null)
                return child;
            string sn = slot.Name;
            if (!string.IsNullOrEmpty(sn) && sn.IndexOf("foregrip", StringComparison.OrdinalIgnoreCase) >= 0)
                return child;

            if (depth < 4)
            {
                var nested = child.TryCast<CompoundItem>();
                if (nested != null)
                {
                    var found = FindForegripRecursive(nested, depth + 1);
                    if (found != null)
                        return found;
                }
            }
        }
        return null;
    }

    private static void ApplyCalibrationCache(DualRigState state)
    {
        state.ActiveRig = CalibrationStore.GetOrDefaultRig(state.CharacterRigId);
        state.ActiveGrip = CalibrationStore.ResolveActiveGrip(
            state.CharacterRigId,
            state.WeaponSig,
            out state.ActiveMatchedTier,
            out state.ActiveMatchedAim,
            out state.ActiveMatchedKey);
        state.LastCalibrationRevision = CalibrationStore.Revision;
    }

    private static void UpdatePrimaryRigId(DualRigState state)
    {
        var skins = state.Body != null ? state.Body.BodySkins : null;
        if (skins != null)
        {
            var order = new[] { EBodyModelPart.Body, EBodyModelPart.Feet, EBodyModelPart.Head };
            for (int i = 0; i < order.Length; i++)
            {
                if (skins.TryGetValue(order[i], out var lod) && lod != null &&
                    state.RigIdByLodded.TryGetValue(lod.Pointer, out var id) && !string.IsNullOrEmpty(id))
                {
                    state.CharacterRigId = id;
                    return;
                }
            }
        }
        foreach (var kv in state.RigIdByLodded)
        {
            if (!string.IsNullOrEmpty(kv.Value))
            {
                state.CharacterRigId = kv.Value;
                return;
            }
        }
    }

    private static string ResolveRigId(Transform lodRoot)
    {
        var meta = lodRoot != null ? lodRoot.Find(MetaObjectName) : null;
        if (meta != null)
        {
            for (int i = 0; i < meta.childCount; i++)
            {
                string cn = meta.GetChild(i).name;
                if (cn.StartsWith("rig_", StringComparison.OrdinalIgnoreCase) && cn.Length > 4)
                    return cn.Substring(4);
            }
        }
        string n = lodRoot != null ? lodRoot.name : "kuro_dual_rig";
        if (n.EndsWith("(Clone)", StringComparison.Ordinal))
            n = n.Substring(0, n.Length - 7);
        foreach (string suffix in new[] { "_head", "_upper", "_lower" })
        {
            if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                n = n.Substring(0, n.Length - suffix.Length);
                break;
            }
        }
        return string.IsNullOrEmpty(n) ? "kuro_dual_rig" : n;
    }

    internal static PlayerModelView FindPreviewView(PlayerBody body)
    {
        if (body == null)
            return null;
        var bones = body.PlayerBones;
        if ((bones != null && bones.Player != null) || body.GetComponentInParent<Player>() != null)
            return null;
        return body.GetComponentInParent<PlayerModelView>();
    }

    internal static Camera ResolvePreviewCamera(DualRigState state)
    {
        if (state == null || state.Body == null) return null;
        var charRoot = state.Body.transform;
        if (FindPreviewView(state.Body) != null)
        {
            if (state.CalibrationCamera != null && state.CalibrationCamera.isActiveAndEnabled && state.CalibrationCamera.targetTexture != null)
                return state.CalibrationCamera;
            float bestDistance = float.MaxValue;
            int layerMask = 1 << state.Body.gameObject.layer;
            Camera found = null;
            foreach (Camera camera in Camera.allCameras)
            {
                if (camera == null || camera.targetTexture == null || (camera.cullingMask & layerMask) == 0)
                    continue;
                var point = camera.WorldToViewportPoint(charRoot.position);
                float distance = (camera.transform.position - charRoot.position).sqrMagnitude;
                if (point.z > 0f && point.x >= 0f && point.x <= 1f && distance < bestDistance)
                {
                    bestDistance = distance;
                    found = camera;
                }
            }
            if (found != null)
            {
                state.CalibrationCamera = found;
                return found;
            }
        }
        return state.CalibrationCamera != null ? state.CalibrationCamera : Camera.main;
    }

    internal static Quaternion GetCalibrationBasis(DualRigState state, Transform charRoot, bool hasOffsets)
    {
        Vector3 forward = Vector3.ProjectOnPlane(charRoot.forward, Vector3.up);
        if (hasOffsets && !state.ActiveRig.UseBodyCalibrationAxes)
        {
            if (Time.frameCount >= state.NextCameraCheck)
            {
                state.NextCameraCheck = Time.frameCount + 30;
                state.CalibrationCamera = Camera.main;
                if (FindPreviewView(state.Body) != null)
                {
                    float bestDistance = float.MaxValue;
                    int layerMask = 1 << state.Body.gameObject.layer;
                    foreach (Camera camera in Camera.allCameras)
                    {
                        if (camera == null || camera.targetTexture == null || (camera.cullingMask & layerMask) == 0)
                            continue;
                        var point = camera.WorldToViewportPoint(charRoot.position);
                        float distance = (camera.transform.position - charRoot.position).sqrMagnitude;
                        if (point.z > 0f && point.x >= 0f && point.x <= 1f && distance < bestDistance)
                        {
                            bestDistance = distance;
                            state.CalibrationCamera = camera;
                        }
                    }
                }
            }
            var current = state.CalibrationCamera;
            if (current != null)
            {
                var cameraForward = Vector3.ProjectOnPlane(current.transform.forward, Vector3.up);
                if (cameraForward.sqrMagnitude < 1e-5f)
                    cameraForward = Vector3.Cross(current.transform.right, Vector3.up);
                if (cameraForward.sqrMagnitude >= 1e-5f)
                    forward = cameraForward;
            }
        }
        return Quaternion.LookRotation(forward.sqrMagnitude >= 1e-5f ? forward : Vector3.forward, Vector3.up);
    }

    private static void SolveTwoBoneArmIK(
        ref ArmIKChain chain,
        Transform charRoot,
        float ikWeight,
        float clavicleWeight,
        float elbowOutBias,
        float armStretchMax,
        Vector3 palmWorldOffset,
        Quaternion palmWristDelta,
        float rigScale,
        float autoGripWeight,
        out Vector3 solvedTargetWorld)
    {
        Quaternion palmRotation = palmWristDelta * (chain.EftPalm.rotation * chain.QMapPalm);
        Vector3 baseWrist = chain.EftPalm.position;
        if (autoGripWeight > 0.001f && chain.HasAutoGrip)
        {
            Vector3 eftGripWorld = 0.25f * baseWrist + 0.30f * chain.EftDigit11.position +
                0.25f * chain.EftDigit21.position + 0.20f * chain.EftDigit31.position;
            Vector3 autoWrist = eftGripWorld - palmRotation * (chain.ForearmBind.WristToGripLocal * rigScale);
            baseWrist = Vector3.Lerp(baseWrist, autoWrist, autoGripWeight);
        }
        solvedTargetWorld = baseWrist + palmWorldOffset;

        Vector3 shoulderPos = chain.KuroUpperarm.position;
        Vector3 elbowPos = chain.KuroForearm.position;
        Vector3 wristPos = chain.KuroPalm.position;

        float lenUpper = Vector3.Distance(shoulderPos, elbowPos);
        float lenFore = Vector3.Distance(elbowPos, wristPos);
        if (lenUpper < 0.05f || lenFore < 0.05f)
            return;

        Vector3 targetWorld = Vector3.Lerp(wristPos, solvedTargetWorld, ikWeight);
        float maxReach = (lenUpper + lenFore) * 0.994f;

        if (clavicleWeight > 0.001f && chain.KuroClavicle != null)
        {
            Vector3 clavPos = chain.KuroClavicle.position;
            float distNow = Vector3.Distance(shoulderPos, targetWorld);
            float threshold = maxReach * 0.78f;
            if (distNow > threshold)
            {
                Vector3 curShDir = (shoulderPos - clavPos).normalized;
                Vector3 toTarget = (targetWorld - clavPos).normalized;
                if (curShDir.sqrMagnitude > 1e-5f && toTarget.sqrMagnitude > 1e-5f)
                {
                    float pullFrac = Mathf.Clamp01((distNow - threshold) / 0.14f) * clavicleWeight;
                    Quaternion fullPull = Quaternion.FromToRotation(curShDir, toTarget);
                    fullPull.ToAngleAxis(out float ang, out Vector3 axis);
                    if (ang > 180f) ang -= 360f;
                    float clampedAng = Mathf.Clamp(ang, -22f, 22f) * pullFrac;
                    if (Mathf.Abs(clampedAng) > 0.05f && axis.sqrMagnitude > 1e-5f)
                    {
                        chain.KuroClavicle.rotation = Quaternion.AngleAxis(clampedAng, axis) * chain.KuroClavicle.rotation;
                        shoulderPos = chain.KuroUpperarm.position;
                        elbowPos = chain.KuroForearm.position;
                    }
                }
            }
        }

        Vector3 toPalm = targetWorld - shoulderPos;
        float rawDist = toPalm.magnitude;
        if (rawDist < 1e-5f)
            return;

        const float elbowBendReserve = 0.012f;
        var bind = chain.ForearmBind;
        if (bind != null)
        {
            float stretch = Mathf.Clamp(rawDist - (lenUpper + lenFore - elbowBendReserve), 0f, armStretchMax);
            if (stretch > 1e-5f)
            {
                float factor = 1f + stretch / lenFore;
                for (int i = 0; i < bind.TwistBones.Length; i++)
                {
                    var bone = bind.TwistBones[i];
                    if (bone != null && bone.parent == chain.KuroForearm)
                        bone.localPosition = bind.TwistPositions[i] * factor;
                }
                chain.KuroPalm.localPosition = bind.PalmLocalPosition * factor;
                lenFore = Vector3.Distance(chain.KuroForearm.position, chain.KuroPalm.position);
            }
        }
        maxReach = lenUpper + lenFore - elbowBendReserve;
        float minReach = Mathf.Min(maxReach, Mathf.Abs(lenUpper - lenFore) + 0.02f);
        float d = Mathf.Clamp(rawDist, minReach, maxReach);
        Vector3 dirTarget = toPalm / rawDist;
        Vector3 targetClamped = shoulderPos + dirTarget * d;

        float cosA = Mathf.Clamp((lenUpper * lenUpper + d * d - lenFore * lenFore) / (2f * lenUpper * d), -1f, 1f);
        float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));

        Vector3 eftArmVec = chain.EftForearm.position - chain.EftUpperarm.position;
        float sideSign = chain.IsLeft ? -1f : 1f;
        Vector3 biasVec = charRoot.right * (sideSign * elbowOutBias) - charRoot.up * (Mathf.Abs(elbowOutBias) * 0.5f);
        Vector3 poleHint = eftArmVec + biasVec;
        Vector3 pole = poleHint - dirTarget * Vector3.Dot(poleHint, dirTarget);

        if (pole.sqrMagnitude < 1e-6f)
        {
            Vector3 kArmVec = elbowPos - shoulderPos;
            pole = kArmVec - dirTarget * Vector3.Dot(kArmVec, dirTarget);
        }
        if (pole.sqrMagnitude < 1e-6f)
        {
            Vector3 fallback = charRoot.right * sideSign - charRoot.up;
            pole = fallback - dirTarget * Vector3.Dot(fallback, dirTarget);
        }
        Vector3 bendAxis = pole.normalized;

        Vector3 desiredElbow = shoulderPos + dirTarget * (lenUpper * cosA) + bendAxis * (lenUpper * sinA);

        Vector3 curUpperDir = (chain.KuroForearm.position - shoulderPos).normalized;
        Vector3 newUpperDir = (desiredElbow - shoulderPos).normalized;
        if (Vector3.Dot(curUpperDir, newUpperDir) > -0.9995f)
            chain.KuroUpperarm.rotation = Quaternion.FromToRotation(curUpperDir, newUpperDir) * chain.KuroUpperarm.rotation;

        chain.KuroForearm.rotation = chain.EftForearm.rotation * chain.QMapForearm;
        Vector3 newElbow = chain.KuroForearm.position;
        Vector3 curForeDir = (chain.KuroPalm.position - newElbow).normalized;
        Vector3 newForeDir = (targetClamped - newElbow).normalized;
        if (Vector3.Dot(curForeDir, newForeDir) > -0.9995f)
            chain.KuroForearm.rotation = Quaternion.FromToRotation(curForeDir, newForeDir) * chain.KuroForearm.rotation;

        if (bind != null)
            DistributeForearmTwist(chain.KuroForearm, chain.KuroPalm, palmRotation, bind);
        else
            chain.KuroPalm.rotation = palmRotation;
    }

    private static readonly float[] ForearmTwistWeights = { 0.60f, 0.25f, 0.50f, 0.75f };

    private static void DistributeForearmTwist(Transform forearm, Transform palm, Quaternion palmRotation, ForearmBindPose bind)
    {
        Vector3 wrist = palm.position;
        Quaternion inverseForearm = Quaternion.Inverse(forearm.rotation);
        Vector3 axis = inverseForearm * (wrist - forearm.position).normalized;
        Quaternion relative = inverseForearm * palmRotation * Quaternion.Inverse(bind.PalmRelativeRotation);
        float projection = relative.x * axis.x + relative.y * axis.y + relative.z * axis.z;
        if (Mathf.Abs(projection) + Mathf.Abs(relative.w) > 1e-6f)
        {
            float twist = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(projection, relative.w) * Mathf.Rad2Deg);
            twist = Mathf.Clamp(twist, -150f, 150f);
            for (int i = 0; i < bind.TwistBones.Length; i++)
            {
                var bone = bind.TwistBones[i];
                if (bone != null && bone.parent == forearm)
                    bone.localRotation = Quaternion.AngleAxis(twist * ForearmTwistWeights[i], axis) * bind.TwistRotations[i];
            }
        }
        // The main twist bone is the wrist's parent. Restore the solved contact point after rolling it.
        palm.SetPositionAndRotation(wrist, palmRotation);
    }

    private static bool TryGetLowestClearance(
        DualRigState state,
        Vector3 rootPos,
        Vector3 up,
        float rigScale,
        out float eftLowest,
        out float kuroLowest)
    {
        eftLowest = float.MaxValue;
        kuroLowest = float.MaxValue;

        if (state.EftLFoot != null)
            eftLowest = Mathf.Min(eftLowest, Vector3.Dot(state.EftLFoot.position - rootPos, up) - EftFootBindHeight);
        if (state.EftRFoot != null)
            eftLowest = Mathf.Min(eftLowest, Vector3.Dot(state.EftRFoot.position - rootPos, up) - EftFootBindHeight);
        if (state.EftLToe != null)
            eftLowest = Mathf.Min(eftLowest, Vector3.Dot(state.EftLToe.position - rootPos, up) - EftToeBindHeight);
        if (state.EftRToe != null)
            eftLowest = Mathf.Min(eftLowest, Vector3.Dot(state.EftRToe.position - rootPos, up) - EftToeBindHeight);

        float kFootSoleOffset = (state.KuroFootBindHeight - KuroShoeSoleOffset) * rigScale;
        float kToeSoleOffset = (state.KuroToeBindHeight - KuroShoeSoleOffset) * rigScale;

        if (state.KuroLFoot != null)
            kuroLowest = Mathf.Min(kuroLowest, Vector3.Dot(state.KuroLFoot.position - rootPos, up) - kFootSoleOffset);
        if (state.KuroRFoot != null)
            kuroLowest = Mathf.Min(kuroLowest, Vector3.Dot(state.KuroRFoot.position - rootPos, up) - kFootSoleOffset);
        if (state.KuroLToe != null)
            kuroLowest = Mathf.Min(kuroLowest, Vector3.Dot(state.KuroLToe.position - rootPos, up) - kToeSoleOffset);
        if (state.KuroRToe != null)
            kuroLowest = Mathf.Min(kuroLowest, Vector3.Dot(state.KuroRToe.position - rootPos, up) - kToeSoleOffset);

        return eftLowest < 100f && kuroLowest < 100f;
    }

    private static void CacheKuroBindLandmarks(DualRigState state)
    {
        state.BoneByName.TryGetValue("Kuro_Waist", out state.KuroWaist);
        if (state.KuroWaist != null)
            state.WaistBindLocalPos = state.KuroWaist.localPosition;

        Vector3 rootPos = state.SharedSkeletonRoot.position;
        Vector3 up = state.SharedSkeletonRoot.up;

        if (state.BoneByName.TryGetValue("Kuro_Pelvis", out state.KuroPelvis) && state.KuroPelvis != null)
            state.KuroPelvisBindHeight = Vector3.Dot(state.KuroPelvis.position - rootPos, up);
        else
            state.KuroPelvisBindHeight = 1.0962f;

        if (state.BoneByName.TryGetValue("Kuro_LFoot", out state.KuroLFoot) && state.KuroLFoot != null)
            state.KuroFootBindHeight = Vector3.Dot(state.KuroLFoot.position - rootPos, up);
        else
            state.KuroFootBindHeight = 0.1518f;

        state.BoneByName.TryGetValue("Kuro_RFoot", out state.KuroRFoot);

        if (state.BoneByName.TryGetValue("Kuro_LToe", out state.KuroLToe) && state.KuroLToe != null)
            state.KuroToeBindHeight = Vector3.Dot(state.KuroLToe.position - rootPos, up);
        else
            state.KuroToeBindHeight = 0.0506f;

        state.BoneByName.TryGetValue("Kuro_RToe", out state.KuroRToe);
        state.LeftForearmBind = CaptureForearmBind(state, "Kuro_L");
        state.RightForearmBind = CaptureForearmBind(state, "Kuro_R");
    }

    private static ForearmBindPose CaptureForearmBind(DualRigState state, string prefix)
    {
        if (!state.BoneByName.TryGetValue(prefix + "Forearm", out var forearm) ||
            !state.BoneByName.TryGetValue(prefix + "Palm", out var palm) ||
            forearm == null || palm == null)
            return null;

        var bind = new ForearmBindPose
        {
            PalmLocalPosition = palm.localPosition,
            PalmRelativeRotation = Quaternion.Inverse(forearm.rotation) * palm.rotation
        };
        if (state.BoneByName.TryGetValue(prefix + "Digit11", out var d11) && d11 != null &&
            state.BoneByName.TryGetValue(prefix + "Digit21", out var d21) && d21 != null &&
            state.BoneByName.TryGetValue(prefix + "Digit31", out var d31) && d31 != null)
        {
            Vector3 wrist = palm.position;
            Vector3 gripBindWorld = 0.25f * wrist + 0.30f * d11.position + 0.25f * d21.position + 0.20f * d31.position;
            float bindScale = state.SharedSkeletonRoot != null ? Mathf.Max(0.1f, state.SharedSkeletonRoot.localScale.x) : 1f;
            bind.WristToGripLocal = Quaternion.Inverse(palm.rotation) * ((gripBindWorld - wrist) / bindScale);
            bind.HasGripCenter = true;
        }

        for (int i = 0; i < bind.TwistBones.Length; i++)
        {
            string suffix = i == 0 ? "" : i.ToString();
            if (!state.BoneByName.TryGetValue(prefix + "ForearmTwist" + suffix, out var bone) ||
                bone == null || bone.parent != forearm)
                continue;
            bind.TwistBones[i] = bone;
            bind.TwistPositions[i] = bone.localPosition;
            bind.TwistRotations[i] = bone.localRotation;
        }
        return palm.parent == forearm || (bind.TwistBones[0] != null && palm.parent == bind.TwistBones[0]) ? bind : null;
    }

    private static void TryResolveEftBindings(DualRigState state)
    {
        var skel = state.Body != null ? state.Body.SkeletonRootJoint : null;
        var eftDict = skel != null ? skel.Bones : null;
        if (eftDict == null || eftDict.Count == 0)
            return;

        state.BindingsAttempted = true;
        state.RetargetPairs.Clear();
        state.FingerPairs.Clear();
        state.LeftArm = new ArmIKChain { IsLeft = true, ForearmBind = state.LeftForearmBind };
        state.RightArm = new ArmIKChain { IsLeft = false, ForearmBind = state.RightForearmBind };

        var leafLookup = new Dictionary<string, Transform>(StringComparer.Ordinal);
        string sampleKeys = "";
        int sampleCount = 0;

        bool needLeafLookup = false;
        for (int i = 0; i < BoneMappings.Length; i++)
        {
            var m = BoneMappings[i];
            if (!state.BoneByName.TryGetValue(m.KuroName, out var kuroTf) || kuroTf == null)
                continue;
            if (!eftDict.TryGetValue(m.EftPath, out var eftTf) || eftTf == null)
            {
                needLeafLookup = true;
                break;
            }
        }

        if (needLeafLookup)
        {
            try
            {
                var keysList = skel._keys;
                var valsList = skel._values;
                if (keysList != null && valsList != null && keysList.Count == valsList.Count && keysList.Count > 0)
                {
                    for (int i = 0; i < keysList.Count; i++)
                        AddLeafKey(leafLookup, keysList[i], valsList[i], ref sampleKeys, ref sampleCount);
                }
            }
            catch { }

            if (leafLookup.Count == 0)
            {
                foreach (var kv in eftDict)
                    AddLeafKey(leafLookup, kv.Key, kv.Value, ref sampleKeys, ref sampleCount);
            }
        }

        for (int i = 0; i < BoneMappings.Length; i++)
        {
            var m = BoneMappings[i];
            if (!state.BoneByName.TryGetValue(m.KuroName, out var kuroTf) || kuroTf == null)
                continue;

            Transform eftTf = null;
            if (!eftDict.TryGetValue(m.EftPath, out eftTf) || eftTf == null)
                leafLookup.TryGetValue(m.EftName, out eftTf);
            if (eftTf == null)
                continue;

            var qMap = new Quaternion(m.Qx, m.Qy, m.Qz, m.Qw);
            state.RetargetPairs.Add(new RetargetBonePair
            {
                EftBone = eftTf,
                KuroBone = kuroTf,
                QMap = qMap,
                KuroName = m.KuroName
            });

            if (m.KuroName == "Kuro_Pelvis") state.EftPelvis = eftTf;
            else if (m.KuroName == "Kuro_LFoot") state.EftLFoot = eftTf;
            else if (m.KuroName == "Kuro_RFoot") state.EftRFoot = eftTf;
            else if (m.KuroName == "Kuro_LToe") state.EftLToe = eftTf;
            else if (m.KuroName == "Kuro_RToe") state.EftRToe = eftTf;
            else if (m.KuroName == "Kuro_LClavicle") state.LeftArm.KuroClavicle = kuroTf;
            else if (m.KuroName == "Kuro_LUpperarm") { state.LeftArm.KuroUpperarm = kuroTf; state.LeftArm.EftUpperarm = eftTf; }
            else if (m.KuroName == "Kuro_LForearm") { state.LeftArm.KuroForearm = kuroTf; state.LeftArm.EftForearm = eftTf; state.LeftArm.QMapForearm = qMap; }
            else if (m.KuroName == "Kuro_LPalm") { state.LeftArm.KuroPalm = kuroTf; state.LeftArm.EftPalm = eftTf; state.LeftArm.QMapPalm = qMap; }
            else if (m.KuroName == "Kuro_RClavicle") state.RightArm.KuroClavicle = kuroTf;
            else if (m.KuroName == "Kuro_RUpperarm") { state.RightArm.KuroUpperarm = kuroTf; state.RightArm.EftUpperarm = eftTf; }
            else if (m.KuroName == "Kuro_RForearm") { state.RightArm.KuroForearm = kuroTf; state.RightArm.EftForearm = eftTf; state.RightArm.QMapForearm = qMap; }
            else if (m.KuroName == "Kuro_RPalm") { state.RightArm.KuroPalm = kuroTf; state.RightArm.EftPalm = eftTf; state.RightArm.QMapPalm = qMap; }
        }

        for (int i = 0; i < FingerMappings.Length; i++)
        {
            var f = FingerMappings[i];
            if (!state.BoneByName.TryGetValue(f.KuroName, out var kuroTf) || kuroTf == null)
                continue;

            Transform eftTf = null;
            if (!eftDict.TryGetValue(f.EftPath, out eftTf) || eftTf == null)
            {
                if (!needLeafLookup)
                {
                    needLeafLookup = true;
                    foreach (var kv in eftDict)
                        AddLeafKey(leafLookup, kv.Key, kv.Value, ref sampleKeys, ref sampleCount);
                }
                leafLookup.TryGetValue(f.EftName, out eftTf);
            }
            if (eftTf == null)
                continue;

            switch (f.KuroName)
            {
                case "Kuro_LDigit11": state.LeftArm.EftDigit11 = eftTf; break;
                case "Kuro_LDigit21": state.LeftArm.EftDigit21 = eftTf; break;
                case "Kuro_LDigit31": state.LeftArm.EftDigit31 = eftTf; break;
                case "Kuro_RDigit11": state.RightArm.EftDigit11 = eftTf; break;
                case "Kuro_RDigit21": state.RightArm.EftDigit21 = eftTf; break;
                case "Kuro_RDigit31": state.RightArm.EftDigit31 = eftTf; break;
            }

            bool isLeft = f.KuroName.IndexOf("_L", StringComparison.Ordinal) >= 0;
            bool isThumb = f.KuroName.IndexOf("Digit1", StringComparison.Ordinal) >= 0;
            char jointChar = f.KuroName[f.KuroName.Length - 1];
            float baseGain = jointChar == '1' ? 30f : (jointChar == '2' ? 45f : 35f);
            if (isThumb) baseGain *= 0.45f;

            state.FingerPairs.Add(new FingerRetargetPair
            {
                EftBone = eftTf,
                KuroBone = kuroTf,
                QMap = new Quaternion(f.Qx, f.Qy, f.Qz, f.Qw),
                IsLeft = isLeft,
                CurlGainDeg = baseGain
            });
        }

        if (state.RetargetPairs.Count < BoneMappings.Length)
        {
            KuroDualRigPlugin.LogSource.LogWarning(
                $"[KuroDualRig] Partial bone match: {state.RetargetPairs.Count}/{BoneMappings.Length} " +
                $"(eftDictCount={eftDict.Count}, samples=[{sampleKeys}])");
        }
    }

    private static void AddLeafKey(
        Dictionary<string, Transform> leafLookup,
        string fullKey,
        Transform tf,
        ref string sampleKeys,
        ref int sampleCount)
    {
        if (string.IsNullOrEmpty(fullKey) || tf == null)
            return;

        if (sampleCount < 3)
        {
            sampleKeys = sampleCount == 0 ? fullKey : sampleKeys + "; " + fullKey;
            sampleCount++;
        }

        int slash = fullKey.LastIndexOf('/');
        string leaf = slash >= 0 ? fullKey.Substring(slash + 1) : fullKey;
        if (!leafLookup.ContainsKey(leaf))
            leafLookup[leaf] = tf;

        string spaced = leaf.Replace('_', ' ');
        if (!leafLookup.ContainsKey(spaced))
            leafLookup[spaced] = tf;
    }

    private static void EnsureDriver(DualRigState state)
    {
        if (state.Driver != null) return;
        var go = state.Body.gameObject;
        var existing = go.GetComponent<DualRigDriver>();
        state.Driver = existing != null ? existing : go.AddComponent<DualRigDriver>();
        state.DriverPtr = state.Driver.Pointer;
        RigsByDriver[state.DriverPtr] = state;
    }

    private static Transform EnsureSharedBone(Transform src, Transform localSkelRoot, DualRigState state, ref int transplanted)
    {
        if (src == null || src == localSkelRoot)
            return state.SharedSkeletonRoot;

        if (state.BoneByName.TryGetValue(src.name, out var existing) && existing != null)
            return existing;

        Transform sharedParent = EnsureSharedBone(src.parent, localSkelRoot, state, ref transplanted);
        if (src.parent != sharedParent)
        {
            Vector3 lp = src.localPosition;
            Quaternion lr = src.localRotation;
            Vector3 ls = src.localScale;
            src.SetParent(sharedParent, false);
            src.localPosition = lp;
            src.localRotation = lr;
            src.localScale = ls;
        }
        src.gameObject.layer = state.SharedSkeletonRoot.gameObject.layer;
        state.BoneByName[src.name] = src;
        transplanted++;
        return src;
    }

    private static void RebindRendererToSharedSkeleton(SkinnedMeshRenderer smr, Transform localSkelRoot, DualRigState state, string partLabel)
    {
        var origBones = smr.bones;
        if (origBones == null || origBones.Length == 0)
        {
            KuroDualRigPlugin.LogSource.LogWarning($"[KuroDualRig] {partLabel} has empty bones array.");
            return;
        }

        int rebound = 0;
        int transplanted = 0;
        var mapped = new Il2CppReferenceArray<Transform>(origBones.Length);
        for (int i = 0; i < origBones.Length; i++)
        {
            var src = origBones[i];
            if (src != null && state.BoneByName.TryGetValue(src.name, out var shared) && shared != null)
            {
                mapped[i] = shared;
                rebound++;
            }
            else if (src != null)
            {
                mapped[i] = EnsureSharedBone(src, localSkelRoot, state, ref transplanted);
                rebound++;
            }
            else
            {
                mapped[i] = state.SharedSkeletonRoot;
            }
        }
        smr.bones = mapped;

        if (smr.rootBone != null)
            smr.rootBone = EnsureSharedBone(smr.rootBone, localSkelRoot, state, ref transplanted);

        if (transplanted > 0)
            KuroDualRigPlugin.LogSource.LogInfo($"[KuroDualRig] {partLabel} transplanted {transplanted} extra outfit bones onto SharedSkeletonRoot ({rebound}/{origBones.Length} bound).");
    }

    private static string ResolvePartLabel(Transform lodRoot)
    {
        var meta = lodRoot != null ? lodRoot.Find(MetaObjectName) : null;
        if (meta != null && meta.childCount > 0)
            return meta.GetChild(0).name;
        return lodRoot != null ? lodRoot.name : "unknown";
    }

    private static void SetLayerRecursive(Transform root, int layer)
    {
        if (root == null) return;
        var all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            var t = all[i];
            if (t != null) t.gameObject.layer = layer;
        }
    }

    public static void LogErrorOnce(string key, Exception ex)
    {
        if (LoggedErrors.Add(key))
            KuroDualRigPlugin.LogSource.LogError($"[KuroDualRig] {key} exception: {ex}");
    }
}

public sealed class DualRigDriver : MonoBehaviour
{
    public DualRigDriver(IntPtr pointer) : base(pointer) { }

    private void LateUpdate()
    {
        try
        {
            DualRigManager.TickDriver(Pointer);
        }
        catch (Exception ex)
        {
            DualRigManager.LogErrorOnce("DualRigDriver.LateUpdate", ex);
        }
    }
}
