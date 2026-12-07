using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;

namespace KuroDualRig;

internal enum CalibrationTier
{
    FamilyGripState = 0, // e.g. fam:LongGun:fg or fam:LongGun:nofg
    Family = 1,          // e.g. fam:LongGun / fam:Handgun
    Weapon = 2,          // e.g. wpn:<WeaponTemplateId>
    ExactCombo = 3       // e.g. combo:<WeaponTemplateId>:<ForegripTemplateId|none>
}

internal struct CharacterRigValues
{
    public const float MinRigScale = 0.75f;
    public const float MaxRigScale = 1.35f;
    public const float DefaultRigScale = 1.00f;
    public const float MinGroundOffsetCm = -30.0f;
    public const float MaxGroundOffsetCm = 30.0f;
    public const float DefaultGroundOffsetCm = 0.0f;
    public const float DefaultChestAnchor = 0.75f;
    public const float DefaultArmStretch = 0.04f;
    public const float DefaultAutoGripWeight = 1.00f;
    public const float DefaultAutoFingerCurlDeg = 14f;
    public const float MaxAutoFingerCurlDeg = 30f;

    public float RigScale;
    public float GroundOffsetCm;
    public float ShoulderWidthCm;
    public float ShoulderHeightCm;
    public float ShoulderForwardCm;
    public float ClavicleSlopeDeg;
    public float HandIKWeight;
    public float ClaviclePull;
    public float ElbowOutBias;
    public float ChestAnchorWeight;
    public float TorsoForwardBias;
    public float ArmStretchMax;
    public float AutoGripWeight;
    public float AutoFingerCurlDeg;
    public bool UseBodyCalibrationAxes;
    public bool EnableFingerRetarget;

    public static CharacterRigValues CreateDefault() => new()
    {
        RigScale = DefaultRigScale,
        GroundOffsetCm = DefaultGroundOffsetCm,
        HandIKWeight = 1.00f,
        ClaviclePull = 0.35f,
        ElbowOutBias = 0.04f,
        ChestAnchorWeight = DefaultChestAnchor,
        ArmStretchMax = DefaultArmStretch,
        AutoGripWeight = DefaultAutoGripWeight,
        AutoFingerCurlDeg = DefaultAutoFingerCurlDeg,
        UseBodyCalibrationAxes = true,
        EnableFingerRetarget = true
    };
}

internal struct GripValues
{
    public const float PositionLimit = 35f;
    public const float WristLimit = 180f;

    // Offsets in centimeters, resolved in the character's selected calibration basis.
    public float SupportPosX, SupportPosY, SupportPosZ;
    public float SupportWristX, SupportWristY, SupportWristZ;
    public float PrimaryPosX, PrimaryPosY, PrimaryPosZ;
    public float PrimaryWristX, PrimaryWristY, PrimaryWristZ;
    public float LeftCurlPct, RightCurlPct;

    public bool HasAnyPositionOrWrist =>
        Mathf.Abs(SupportPosX) > 0.01f || Mathf.Abs(SupportPosY) > 0.01f || Mathf.Abs(SupportPosZ) > 0.01f ||
        Mathf.Abs(SupportWristX) > 0.05f || Mathf.Abs(SupportWristY) > 0.05f || Mathf.Abs(SupportWristZ) > 0.05f ||
        Mathf.Abs(PrimaryPosX) > 0.01f || Mathf.Abs(PrimaryPosY) > 0.01f || Mathf.Abs(PrimaryPosZ) > 0.01f ||
        Mathf.Abs(PrimaryWristX) > 0.05f || Mathf.Abs(PrimaryWristY) > 0.05f || Mathf.Abs(PrimaryWristZ) > 0.05f;

    public bool IsZero =>
        !HasAnyPositionOrWrist &&
        Mathf.Abs(LeftCurlPct) <= 0.1f &&
        Mathf.Abs(RightCurlPct) <= 0.1f;

    public float GetField(int index) => index switch
    {
        0 => SupportPosX,
        1 => SupportPosY,
        2 => SupportPosZ,
        3 => SupportWristX,
        4 => SupportWristY,
        5 => SupportWristZ,
        6 => PrimaryPosX,
        7 => PrimaryPosY,
        8 => PrimaryPosZ,
        9 => PrimaryWristX,
        10 => PrimaryWristY,
        11 => PrimaryWristZ,
        12 => LeftCurlPct,
        13 => RightCurlPct,
        _ => 0f
    };

    public void SetField(int index, float val)
    {
        switch (index)
        {
            case 0: SupportPosX = val; break;
            case 1: SupportPosY = val; break;
            case 2: SupportPosZ = val; break;
            case 3: SupportWristX = val; break;
            case 4: SupportWristY = val; break;
            case 5: SupportWristZ = val; break;
            case 6: PrimaryPosX = val; break;
            case 7: PrimaryPosY = val; break;
            case 8: PrimaryPosZ = val; break;
            case 9: PrimaryWristX = val; break;
            case 10: PrimaryWristY = val; break;
            case 11: PrimaryWristZ = val; break;
            case 12: LeftCurlPct = val; break;
            case 13: RightCurlPct = val; break;
        }
    }
}

internal struct WeaponSignature
{
    public object ItemRef;
    public string Family;       // "Unarmed", "Handgun", "LongGun", "Melee", "Item"
    public string WeaponId;     // TemplateId or ""
    public string WeaponName;   // Display name
    public string ForegripId;   // Foregrip TemplateId or ""
    public string ForegripName; // Display name or ""
    public bool IsAiming;
}

internal static class CalibrationStore
{
    private static readonly string StorePath = Path.Combine(BepInEx.Paths.ConfigPath, "KuroDualRig.Profiles.json");
    private static readonly Dictionary<string, CharacterRigValues> RigMap = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, GripValues> GripMap = new(StringComparer.Ordinal);

    private static float _pendingSaveAt = -1f;
    private static int _revision = 1;

    public static int Revision => _revision;
    public static int SavedGripCount => GripMap.Count;
    public static int SavedRigCount => RigMap.Count;

    public static void Load()
    {
        RigMap.Clear();
        GripMap.Clear();

        if (!File.Exists(StorePath))
            return;

        try
        {
            string[] lines = File.ReadAllLines(StorePath, Encoding.UTF8);
            string section = "";
            string currentKey = null;
            CharacterRigValues curRig = CharacterRigValues.CreateDefault();
            GripValues curGrip = default;

            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line == "{" || line == "}" || line == "},")
                    continue;

                if (line.StartsWith("\"rigs\"", StringComparison.Ordinal))
                {
                    CommitEntry(section, currentKey, curRig, curGrip);
                    section = "rigs";
                    currentKey = null;
                    continue;
                }
                if (line.StartsWith("\"grips\"", StringComparison.Ordinal))
                {
                    CommitEntry(section, currentKey, curRig, curGrip);
                    section = "grips";
                    currentKey = null;
                    continue;
                }

                if (line.EndsWith("{", StringComparison.Ordinal))
                {
                    CommitEntry(section, currentKey, curRig, curGrip);
                    currentKey = ExtractQuotedKey(line);
                    curRig = CharacterRigValues.CreateDefault();
                    curGrip = default;
                    continue;
                }

                if (currentKey == null)
                    continue;

                int colon = line.IndexOf(':');
                if (colon <= 0)
                    continue;

                string field = ExtractQuotedKey(line.Substring(0, colon));
                string valRaw = line.Substring(colon + 1).Trim().TrimEnd(',');
                if (section == "rigs")
                {
                    if (field == "rigScale" && TryParseFloat(valRaw, out float f0)) curRig.RigScale = Mathf.Clamp(f0, CharacterRigValues.MinRigScale, CharacterRigValues.MaxRigScale);
                    else if (field == "groundOffsetCm" && TryParseFloat(valRaw, out float fOff)) curRig.GroundOffsetCm = Mathf.Clamp(fOff, CharacterRigValues.MinGroundOffsetCm, CharacterRigValues.MaxGroundOffsetCm);
                    else if (field == "shoulderWidthCm" && TryParseFloat(valRaw, out float fSw)) curRig.ShoulderWidthCm = Mathf.Clamp(fSw, -5f, 5f);
                    else if (field == "shoulderHeightCm" && TryParseFloat(valRaw, out float fSh)) curRig.ShoulderHeightCm = Mathf.Clamp(fSh, -5f, 5f);
                    else if (field == "shoulderForwardCm" && TryParseFloat(valRaw, out float fSf)) curRig.ShoulderForwardCm = Mathf.Clamp(fSf, -4f, 4f);
                    else if (field == "clavicleSlopeDeg" && TryParseFloat(valRaw, out float fCs)) curRig.ClavicleSlopeDeg = Mathf.Clamp(fCs, -20f, 20f);
                    else if (field == "handIK" && TryParseFloat(valRaw, out float f1)) curRig.HandIKWeight = Mathf.Clamp01(f1);
                    else if (field == "clavicle" && TryParseFloat(valRaw, out float f2)) curRig.ClaviclePull = Mathf.Clamp01(f2);
                    else if (field == "elbowBias" && TryParseFloat(valRaw, out float f3)) curRig.ElbowOutBias = Mathf.Clamp(f3, -0.25f, 0.25f);
                    else if (field == "chestAnchor" && TryParseFloat(valRaw, out float chest)) curRig.ChestAnchorWeight = Mathf.Clamp01(chest);
                    else if (field == "torsoForwardBias" && TryParseFloat(valRaw, out float torso)) curRig.TorsoForwardBias = Mathf.Clamp(torso, -0.15f, 0.15f);
                    else if (field == "armStretchMax" && TryParseFloat(valRaw, out float stretch)) curRig.ArmStretchMax = Mathf.Clamp(stretch, 0f, 0.06f);
                    else if (field == "autoGrip" && TryParseFloat(valRaw, out float autoGrip)) curRig.AutoGripWeight = Mathf.Clamp01(autoGrip);
                    else if (field == "autoCurl" && TryParseFloat(valRaw, out float autoCurl)) curRig.AutoFingerCurlDeg = Mathf.Clamp(autoCurl, 0f, CharacterRigValues.MaxAutoFingerCurlDeg);
                    else if (field == "useBodyCalibrationAxes") curRig.UseBodyCalibrationAxes = valRaw.Equals("true", StringComparison.OrdinalIgnoreCase);
                    else if (field == "fingers") curRig.EnableFingerRetarget = valRaw.Equals("true", StringComparison.OrdinalIgnoreCase);
                }
                else if (section == "grips")
                {
                    if (!TryParseFloat(valRaw, out float f)) continue;
                    float pos = Mathf.Clamp(f, -GripValues.PositionLimit, GripValues.PositionLimit);
                    float wrist = Mathf.Clamp(f, -GripValues.WristLimit, GripValues.WristLimit);
                    switch (field)
                    {
                        case "supX": curGrip.SupportPosX = pos; break;
                        case "supY": curGrip.SupportPosY = pos; break;
                        case "supZ": curGrip.SupportPosZ = pos; break;
                        case "supRX": curGrip.SupportWristX = wrist; break;
                        case "supRY": curGrip.SupportWristY = wrist; break;
                        case "supRZ": curGrip.SupportWristZ = wrist; break;
                        case "priX": curGrip.PrimaryPosX = pos; break;
                        case "priY": curGrip.PrimaryPosY = pos; break;
                        case "priZ": curGrip.PrimaryPosZ = pos; break;
                        case "priRX": curGrip.PrimaryWristX = wrist; break;
                        case "priRY": curGrip.PrimaryWristY = wrist; break;
                        case "priRZ": curGrip.PrimaryWristZ = wrist; break;
                        case "curlL": curGrip.LeftCurlPct = f; break;
                        case "curlR": curGrip.RightCurlPct = f; break;
                    }
                }
            }

            CommitEntry(section, currentKey, curRig, curGrip);
            _revision++;
            KuroDualRigPlugin.LogSource.LogInfo(
                $"[KuroDualRig] Loaded calibration profiles: rigs={RigMap.Count}, grips={GripMap.Count}");
        }
        catch (Exception ex)
        {
            KuroDualRigPlugin.LogSource.LogWarning($"[KuroDualRig] Failed to load {StorePath}: {ex.Message}");
        }
    }

    public static CharacterRigValues GetOrDefaultRig(string rigId)
    {
        if (!string.IsNullOrEmpty(rigId) && RigMap.TryGetValue(rigId, out var v))
            return v;
        var defaults = CharacterRigValues.CreateDefault();
        defaults.RigScale = Mathf.Clamp(KuroDualRigPlugin.RigScale.Value, CharacterRigValues.MinRigScale, CharacterRigValues.MaxRigScale);
        defaults.GroundOffsetCm = Mathf.Clamp(KuroDualRigPlugin.GroundOffsetCm.Value, CharacterRigValues.MinGroundOffsetCm, CharacterRigValues.MaxGroundOffsetCm);
        defaults.HandIKWeight = Mathf.Clamp01(KuroDualRigPlugin.HandIKWeight.Value);
        defaults.ClaviclePull = Mathf.Clamp01(KuroDualRigPlugin.ClaviclePullWeight.Value);
        defaults.ElbowOutBias = Mathf.Clamp(KuroDualRigPlugin.ElbowOutBias.Value, -0.25f, 0.25f);
        defaults.EnableFingerRetarget = KuroDualRigPlugin.EnableFingerRetarget.Value;
        return defaults;
    }

    public static void SetRig(string rigId, CharacterRigValues values)
    {
        if (string.IsNullOrEmpty(rigId))
            return;
        RigMap[rigId] = values;
        _revision++;
        ScheduleSave();
    }

    public static string BuildKey(string rigId, WeaponSignature sig, CalibrationTier tier, bool aimStance)
    {
        string scope = tier switch
        {
            CalibrationTier.ExactCombo =>
                !string.IsNullOrEmpty(sig.WeaponId)
                    ? $"combo:{sig.WeaponId}:{(string.IsNullOrEmpty(sig.ForegripId) ? "none" : sig.ForegripId)}"
                    : $"fam:{sig.Family}",
            CalibrationTier.Weapon =>
                !string.IsNullOrEmpty(sig.WeaponId)
                    ? $"wpn:{sig.WeaponId}"
                    : $"fam:{sig.Family}",
            CalibrationTier.FamilyGripState =>
                sig.Family == "LongGun"
                    ? $"fam:{sig.Family}:{(string.IsNullOrEmpty(sig.ForegripId) ? "nofg" : "fg")}"
                    : $"fam:{sig.Family}",
            _ => $"fam:{sig.Family}"
        };
        return $"{rigId}|{scope}|{(aimStance ? "aim" : "stand")}";
    }

    public static GripValues ResolveActiveGrip(
        string rigId,
        WeaponSignature sig,
        out CalibrationTier matchedTier,
        out bool matchedAimStance,
        out string matchedKey)
    {
        if (string.IsNullOrEmpty(rigId))
        {
            matchedTier = CalibrationTier.Family;
            matchedAimStance = false;
            matchedKey = "";
            return default;
        }

        // Priority: ExactCombo -> Weapon -> FamilyGripState -> Family; within each, Aim -> Stand
        CalibrationTier[] order =
        {
            CalibrationTier.ExactCombo,
            CalibrationTier.Weapon,
            CalibrationTier.FamilyGripState,
            CalibrationTier.Family
        };

        for (int t = 0; t < order.Length; t++)
        {
            var tier = order[t];
            if (tier == CalibrationTier.ExactCombo && string.IsNullOrEmpty(sig.WeaponId))
                continue;
            if (tier == CalibrationTier.Weapon && string.IsNullOrEmpty(sig.WeaponId))
                continue;

            if (sig.IsAiming)
            {
                string aimKey = BuildKey(rigId, sig, tier, true);
                if (GripMap.TryGetValue(aimKey, out var aimVal) && !aimVal.IsZero)
                {
                    matchedTier = tier;
                    matchedAimStance = true;
                    matchedKey = aimKey;
                    return aimVal;
                }
            }

            string standKey = BuildKey(rigId, sig, tier, false);
            if (GripMap.TryGetValue(standKey, out var standVal) && !standVal.IsZero)
            {
                matchedTier = tier;
                matchedAimStance = false;
                matchedKey = standKey;
                return standVal;
            }
        }

        matchedTier = CalibrationTier.Family;
        matchedAimStance = false;
        matchedKey = BuildKey(rigId, sig, CalibrationTier.Family, false);
        return default;
    }

    public static GripValues GetExactEntry(string key)
    {
        return !string.IsNullOrEmpty(key) && GripMap.TryGetValue(key, out var val) ? val : default;
    }

    public static void SetExactEntry(string key, GripValues val)
    {
        if (string.IsNullOrEmpty(key))
            return;

        if (val.IsZero)
            GripMap.Remove(key);
        else
            GripMap[key] = val;

        _revision++;
        ScheduleSave();
    }

    public static void ScheduleSave()
    {
        _pendingSaveAt = Time.realtimeSinceStartup + 0.45f;
    }

    public static void FlushIfDue(bool force = false)
    {
        if (_pendingSaveAt < 0f && !force)
            return;
        if (!force && Time.realtimeSinceStartup < _pendingSaveAt)
            return;

        _pendingSaveAt = -1f;
        SaveNow();
    }

    public static void SaveNow()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath));
            var sb = new StringBuilder(2048);
            sb.AppendLine("{");

            sb.AppendLine("  \"rigs\": {");
            int ri = 0;
            foreach (var kv in RigMap)
            {
                var r = kv.Value;
                sb.Append("    \"").Append(Escape(kv.Key)).AppendLine("\": {");
                sb.Append("      \"rigScale\": ").Append(Fmt(r.RigScale)).AppendLine(",");
                sb.Append("      \"groundOffsetCm\": ").Append(Fmt(r.GroundOffsetCm)).AppendLine(",");
                sb.Append("      \"shoulderWidthCm\": ").Append(Fmt(r.ShoulderWidthCm)).AppendLine(",");
                sb.Append("      \"shoulderHeightCm\": ").Append(Fmt(r.ShoulderHeightCm)).AppendLine(",");
                sb.Append("      \"shoulderForwardCm\": ").Append(Fmt(r.ShoulderForwardCm)).AppendLine(",");
                sb.Append("      \"clavicleSlopeDeg\": ").Append(Fmt(r.ClavicleSlopeDeg)).AppendLine(",");
                sb.Append("      \"handIK\": ").Append(Fmt(r.HandIKWeight)).AppendLine(",");
                sb.Append("      \"clavicle\": ").Append(Fmt(r.ClaviclePull)).AppendLine(",");
                sb.Append("      \"elbowBias\": ").Append(Fmt(r.ElbowOutBias)).AppendLine(",");
                sb.Append("      \"chestAnchor\": ").Append(Fmt(r.ChestAnchorWeight)).AppendLine(",");
                sb.Append("      \"torsoForwardBias\": ").Append(Fmt(r.TorsoForwardBias)).AppendLine(",");
                sb.Append("      \"armStretchMax\": ").Append(Fmt(r.ArmStretchMax)).AppendLine(",");
                sb.Append("      \"autoGrip\": ").Append(Fmt(r.AutoGripWeight)).AppendLine(",");
                sb.Append("      \"autoCurl\": ").Append(Fmt(r.AutoFingerCurlDeg)).AppendLine(",");
                sb.Append("      \"useBodyCalibrationAxes\": ").Append(r.UseBodyCalibrationAxes ? "true" : "false").AppendLine(",");
                sb.Append("      \"fingers\": ").Append(r.EnableFingerRetarget ? "true" : "false").AppendLine();
                sb.Append("    }").AppendLine(++ri < RigMap.Count ? "," : "");
            }
            sb.AppendLine("  },");

            sb.AppendLine("  \"grips\": {");
            int gi = 0;
            foreach (var kv in GripMap)
            {
                var g = kv.Value;
                sb.Append("    \"").Append(Escape(kv.Key)).AppendLine("\": {");
                sb.Append("      \"supX\": ").Append(Fmt(g.SupportPosX)).AppendLine(",");
                sb.Append("      \"supY\": ").Append(Fmt(g.SupportPosY)).AppendLine(",");
                sb.Append("      \"supZ\": ").Append(Fmt(g.SupportPosZ)).AppendLine(",");
                sb.Append("      \"supRX\": ").Append(Fmt(g.SupportWristX)).AppendLine(",");
                sb.Append("      \"supRY\": ").Append(Fmt(g.SupportWristY)).AppendLine(",");
                sb.Append("      \"supRZ\": ").Append(Fmt(g.SupportWristZ)).AppendLine(",");
                sb.Append("      \"priX\": ").Append(Fmt(g.PrimaryPosX)).AppendLine(",");
                sb.Append("      \"priY\": ").Append(Fmt(g.PrimaryPosY)).AppendLine(",");
                sb.Append("      \"priZ\": ").Append(Fmt(g.PrimaryPosZ)).AppendLine(",");
                sb.Append("      \"priRX\": ").Append(Fmt(g.PrimaryWristX)).AppendLine(",");
                sb.Append("      \"priRY\": ").Append(Fmt(g.PrimaryWristY)).AppendLine(",");
                sb.Append("      \"priRZ\": ").Append(Fmt(g.PrimaryWristZ)).AppendLine(",");
                sb.Append("      \"curlL\": ").Append(Fmt(g.LeftCurlPct)).AppendLine(",");
                sb.Append("      \"curlR\": ").Append(Fmt(g.RightCurlPct)).AppendLine();
                sb.Append("    }").AppendLine(++gi < GripMap.Count ? "," : "");
            }
            sb.AppendLine("  }");
            sb.AppendLine("}");

            string tmp = StorePath + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            File.Copy(tmp, StorePath, true);
            File.Delete(tmp);
        }
        catch (Exception ex)
        {
            KuroDualRigPlugin.LogSource.LogWarning($"[KuroDualRig] Failed to save {StorePath}: {ex.Message}");
        }
    }

    private static void CommitEntry(string section, string key, CharacterRigValues rig, GripValues grip)
    {
        if (string.IsNullOrEmpty(key))
            return;
        if (section == "rigs")
            RigMap[key] = rig;
        else if (section == "grips" && !grip.IsZero)
            GripMap[key] = grip;
    }

    private static string ExtractQuotedKey(string s)
    {
        int q1 = s.IndexOf('"');
        if (q1 < 0) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = q1 + 1; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                char next = s[++i];
                sb.Append(next == '"' ? '"' : next == '\\' ? '\\' : next);
                continue;
            }
            if (c == '"')
                return sb.ToString();
            sb.Append(c);
        }
        return "";
    }

    private static string Escape(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Fmt(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static bool TryParseFloat(string s, out float v) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && float.IsFinite(v);
}
