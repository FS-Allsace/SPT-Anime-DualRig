using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Unity 6000.5.7f1 (48982) data-driven builder for Dual-Rig Head/Upper/Lower bundles
/// plus optional fps_exact first-person Hand bundle, using SPT/GFL2/Face 6000 and Character Mix 6000 shaders.
/// </summary>
public static class DualRig48982Build
{
    private const string FaceShaderName = "SPT/GFL2/Face 6000";
    private const string BodyShaderName = "SPT/GFL2/Character Mix 6000";

    [Serializable] private class BoneDef { public string name; public string jpName; public int parentIndex; public Vector3 worldPos; }
    [Serializable] private class SkeletonData { public float scale; public BoneDef[] bones; }
    [Serializable] private class WeightDef { public string[] bones; public float[] values; }
    [Serializable] private class SlotDef { public string name; public string texture; public int[] indices; }
    [Serializable] private class PartData { public Vector3[] vertices; public Vector3[] normals; public Vector2[] uv; public WeightDef[] weights; public SlotDef[] slots; }

    [Serializable]
    private class SlotRule
    {
        public string slotName;
        public float surface;
        public bool twoSided;
        public float cutoff;
        public string bumpMap;
        public float bumpScale;
        public string rmoMap;
        public string matcapMap;
        public float matcapIntensity;
        public string hairSpecMap;
        public float hairColorize;
        public float stockingMode;
        public float stockingSheer;
        public float stockingFalloffPower;
        public float[] stockingCenterColor;
        public float[] stockingFalloffColor;
        public float[] stockingSkinColor;
    }

    [Serializable]
    private class DualRigSpec
    {
        public string inputDir;
        public string stageBundles;
        public string bundlePrefix;
        public string rigTag;
        public string texDir;
        public string rootBoneName;
        public bool skipEyesPlus;
        public bool spherizeFaceNormals;
        public string handJsonPath;
        public string handTemplatePrefab;
        public string handBundleOut;
        public SlotRule[] rules;
    }

    private static string ResolveProjectRelativePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;
        if (Path.IsPathRooted(path)) return path;
        string projectRoot = Directory.GetParent(Application.dataPath).FullName;
        return Path.GetFullPath(Path.Combine(projectRoot, path));
    }

    private static Shader LoadAndVerifyShader(string assetPath, string shaderName)
    {
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        var sh = AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
        if (!sh) sh = Shader.Find(shaderName);
        if (!sh || !sh.isSupported) throw new IOException($"Shader unavailable: {shaderName} ({assetPath})");
        foreach (var msg in ShaderUtil.GetShaderMessages(sh))
        {
            if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                throw new IOException($"Shader error in {shaderName} line {msg.line}: {msg.message}");
        }
        return sh;
    }

    private static Color ToColor(float[] arr, Color fallback)
    {
        if (arr == null || arr.Length < 3) return fallback;
        return new Color(arr[0], arr[1], arr[2], arr.Length >= 4 ? arr[3] : 1f);
    }

    public static void Build()
    {
        string specPath = Environment.GetEnvironmentVariable("DUAL_RIG_SPEC");
        if (string.IsNullOrWhiteSpace(specPath))
            specPath = "Assets/DualRig48982Spec.json";
        specPath = ResolveProjectRelativePath(specPath);
        if (!File.Exists(specPath))
            throw new FileNotFoundException("Missing DualRigSpec: " + specPath);

        var spec = JsonUtility.FromJson<DualRigSpec>(File.ReadAllText(specPath));
        string inputDir = ResolveProjectRelativePath(spec.inputDir);
        string stageBundles = ResolveProjectRelativePath(spec.stageBundles);
        string prefix = string.IsNullOrEmpty(spec.bundlePrefix) ? "kuro_full_dual_48982" : spec.bundlePrefix;
        string rigTagName = string.IsNullOrEmpty(spec.rigTag) ? "rig_kuro_full_dual" : spec.rigTag;
        string texDir = string.IsNullOrEmpty(spec.texDir) ? "Assets/KuroProgressive/Tex" : spec.texDir.TrimEnd('/');
        string rootBoneName = string.IsNullOrEmpty(spec.rootBoneName) ? "Kuro_Pelvis" : spec.rootBoneName;

        string assetsDir = $"Assets/DualRigBuild/{prefix}";
        string outputDir = $"Assets/Bundles/{prefix}";
        if (Directory.Exists(assetsDir)) Directory.Delete(assetsDir, true);
        if (Directory.Exists(outputDir)) Directory.Delete(outputDir, true);
        Directory.CreateDirectory(assetsDir);
        Directory.CreateDirectory(outputDir);

        var faceShader = LoadAndVerifyShader("Assets/GFL2Face6000.shader", FaceShaderName);
        var bodyShader = LoadAndVerifyShader("Assets/GFL2CharacterMix.shader", BodyShaderName);

        var ruleBySlot = new Dictionary<string, SlotRule>(StringComparer.Ordinal);
        if (spec.rules != null)
        {
            foreach (var r in spec.rules)
                if (!string.IsNullOrEmpty(r.slotName)) ruleBySlot[r.slotName] = r;
        }

        var texCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        Texture2D LoadTex(string filename, bool normalMap, bool sRGB, bool clamp = false)
        {
            if (string.IsNullOrEmpty(filename)) return null;
            string cacheKey = $"{filename}|{normalMap}|{sRGB}|{clamp}";
            if (texCache.TryGetValue(cacheKey, out var cached)) return cached;

            string assetPath = $"{texDir}/{filename}";
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning($"[DualRig48982Build] Texture not found at {assetPath}");
                return null;
            }

            bool dirty = false;
            var targetType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (importer.textureType != targetType) { importer.textureType = targetType; dirty = true; }
            if (importer.sRGBTexture != sRGB) { importer.sRGBTexture = sRGB; dirty = true; }
            if (clamp && importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; dirty = true; }
            if (dirty) importer.SaveAndReimport();

            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            texCache[cacheKey] = tex;
            return tex;
        }

        Material CreateMaterial(string key, int index, SlotDef slot, Vector2[] uvs, bool isHead)
        {
            ruleBySlot.TryGetValue(slot.name, out var rule);
            if (rule == null)
            {
                rule = new SlotRule { slotName = slot.name, surface = 5f, twoSided = true, cutoff = 0f, bumpScale = 0.35f, matcapIntensity = 0.22f };
                Debug.LogWarning($"[DualRig48982Build] Fallback rule for '{slot.name}'");
            }

            var mat = new Material(isHead ? faceShader : bodyShader) { name = $"{key}_{index}_{slot.name}" };
            if (!string.IsNullOrEmpty(slot.texture) && slot.texture != "Textures")
                mat.mainTexture = LoadTex(slot.texture, normalMap: false, sRGB: true);

            mat.SetFloat("_Surface", rule.surface);
            mat.SetFloat("_Cull", rule.twoSided ? (float)CullMode.Off : (float)CullMode.Back);
            mat.SetFloat("_Cutoff", rule.cutoff);
            mat.SetOverrideTag("RenderType", "Opaque");
            mat.renderQueue = rule.cutoff > 0.001f ? (int)RenderQueue.AlphaTest : (int)RenderQueue.Geometry;
            mat.SetFloat("_UseGIFlatten", rule.surface < 0.5f ? 1.0f : 0.85f);

            if (isHead && Math.Abs(rule.surface - 3f) < 0.25f && slot.indices != null && slot.indices.Length > 0)
            {
                var uv = slot.indices.Select(vi => uvs[vi]).ToArray();
                float minU = uv.Min(p => p.x), maxU = uv.Max(p => p.x);
                float minV = uv.Min(p => p.y), maxV = uv.Max(p => p.y);
                mat.SetVector("_IrisUv", new Vector4(minU, minV, 1f / Mathf.Max(maxU - minU, 0.001f), 1f / Mathf.Max(maxV - minV, 0.001f)));
                mat.SetFloat("_VepleyHead", 1f);
            }

            if (isHead && Math.Abs(rule.surface - 1f) < 0.25f)
            {
                if (!string.IsNullOrEmpty(rule.hairSpecMap))
                {
                    var hs = LoadTex(rule.hairSpecMap, normalMap: false, sRGB: false);
                    if (hs) { mat.SetTexture("_HairSpecTex", hs); mat.SetFloat("_HasHairSpec", 1f); }
                }
                mat.SetFloat("_HairColorize", rule.hairColorize);
            }

            if (!string.IsNullOrEmpty(rule.bumpMap))
            {
                var bm = LoadTex(rule.bumpMap, normalMap: true, sRGB: false);
                if (bm) { mat.SetTexture("_BumpMap", bm); mat.SetFloat("_HasBump", 1f); mat.SetFloat("_BumpScale", rule.bumpScale > 0f ? rule.bumpScale : 0.5f); }
            }

            if (!string.IsNullOrEmpty(rule.rmoMap))
            {
                var rmo = LoadTex(rule.rmoMap, normalMap: false, sRGB: false);
                if (rmo) { mat.SetTexture("_RMO", rmo); mat.SetFloat("_HasRMO", 1f); }
            }

            if (!isHead && !string.IsNullOrEmpty(rule.matcapMap))
            {
                var mc = LoadTex(rule.matcapMap, normalMap: false, sRGB: true, clamp: true);
                if (mc) { mat.SetTexture("_MatcapTex", mc); mat.SetFloat("_HasMatcap", 1f); mat.SetFloat("_MatcapIntensity", rule.matcapIntensity); }
            }

            if (!isHead && Math.Abs(rule.surface - 6f) < 0.25f)
            {
                mat.SetFloat("_StockingMode", rule.stockingMode);
                mat.SetFloat("_StockingSheer", rule.stockingSheer);
                mat.SetFloat("_StockingFalloffPower", rule.stockingFalloffPower > 0.05f ? rule.stockingFalloffPower : 1.95f);
                mat.SetColor("_StockingCenterColor", ToColor(rule.stockingCenterColor, new Color(1.0f, 0.91f, 0.89f, 1.0f)));
                mat.SetColor("_StockingFalloffColor", ToColor(rule.stockingFalloffColor, new Color(0.46f, 0.45f, 0.50f, 1.0f)));
                mat.SetColor("_StockingSkinColor", ToColor(rule.stockingSkinColor, new Color(0.94f, 0.75f, 0.68f, 1.0f)));
            }

            AssetDatabase.CreateAsset(mat, $"{assetsDir}/{key}_{index}.mat");
            return mat;
        }

        var skel = JsonUtility.FromJson<SkeletonData>(File.ReadAllText(Path.Combine(inputDir, "Skeleton.json")));
        if (skel == null || skel.bones == null || skel.bones.Length == 0)
            throw new IOException("Invalid Skeleton.json");

        var buildTargets = new List<(string bundleName, string relOut)>();
        var builds = new List<AssetBundleBuild>();

        var partSpecs = new[]
        {
            (key: "head", file: "Head.json", bundleOut: $"heads/{prefix}_head.bundle"),
            (key: "upper", file: "Upper.json", bundleOut: $"{prefix}_upper.bundle"),
            (key: "lower", file: "Lower.json", bundleOut: $"{prefix}_lower.bundle"),
        };

        foreach (var part in partSpecs)
        {
            string bundleName = $"{prefix}_{part.key}.bundle";
            var data = JsonUtility.FromJson<PartData>(File.ReadAllText(Path.Combine(inputDir, part.file)));
            if (data == null || data.vertices == null || data.slots == null)
                throw new IOException("Invalid part json: " + part.file);

            var root = new GameObject($"{prefix}_{part.key}");
            var meta = new GameObject("__KuroDualRigMeta");
            meta.transform.SetParent(root.transform, false);
            new GameObject($"part_{part.key}").transform.SetParent(meta.transform, false);
            new GameObject(rigTagName).transform.SetParent(meta.transform, false);

            var skelRoot = new GameObject("KuroSkeleton");
            skelRoot.transform.SetParent(root.transform, false);

            var boneTransforms = new Transform[skel.bones.Length];
            var bindposes = new Matrix4x4[skel.bones.Length];
            var boneIndexByName = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < skel.bones.Length; i++)
            {
                var bd = skel.bones[i];
                var bGo = new GameObject(bd.name);
                Transform parentTf = bd.parentIndex >= 0 ? boneTransforms[bd.parentIndex] : skelRoot.transform;
                bGo.transform.SetParent(parentTf, false);
                Vector3 parentPos = bd.parentIndex >= 0 ? skel.bones[bd.parentIndex].worldPos : Vector3.zero;
                bGo.transform.localPosition = bd.worldPos - parentPos;
                bGo.transform.localRotation = Quaternion.identity;
                bGo.transform.localScale = Vector3.one;
                boneTransforms[i] = bGo.transform;
                boneIndexByName[bd.name] = i;
                bindposes[i] = Matrix4x4.Translate(-bd.worldPos);
            }

            var meshGo = new GameObject(part.key);
            meshGo.transform.SetParent(root.transform, false);

            var mesh = new Mesh { name = $"{prefix}_{part.key}", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = data.vertices;
            mesh.normals = data.normals;
            mesh.uv = data.uv;
            mesh.bindposes = bindposes;
            mesh.boneWeights = data.weights.Select(w =>
            {
                int Bi(int idx) => idx < w.bones.Length && boneIndexByName.TryGetValue(w.bones[idx], out int bi) ? bi : 0;
                float Bw(int idx) => idx < w.values.Length ? w.values[idx] : 0f;
                return new BoneWeight
                {
                    boneIndex0 = Bi(0), boneIndex1 = Bi(1), boneIndex2 = Bi(2), boneIndex3 = Bi(3),
                    weight0 = Bw(0), weight1 = Bw(1), weight2 = Bw(2), weight3 = Bw(3),
                };
            }).ToArray();

            mesh.subMeshCount = data.slots.Length;
            for (int i = 0; i < data.slots.Length; i++)
            {
                bool skipEyeOverlay = spec.skipEyesPlus && part.key == "head" &&
                    (data.slots[i].name == "Eyes+" || data.slots[i].name == "EyeShadow");
                mesh.SetTriangles(skipEyeOverlay ? Array.Empty<int>() : data.slots[i].indices, i, false);
            }
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            SanitizeTangents(mesh);
            if (spec.spherizeFaceNormals && part.key == "head") ApplySpherizedFaceNormals(mesh);

            AssetDatabase.CreateAsset(mesh, $"{assetsDir}/{prefix}_{part.key}_mesh.asset");

            var smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = boneTransforms;
            int pelvisIdx = boneIndexByName.TryGetValue(rootBoneName, out int pIdx) ? pIdx : 0;
            smr.rootBone = boneTransforms[pelvisIdx];
            smr.localBounds = new Bounds(new Vector3(0f, -0.15f, 0f), new Vector3(1.2f, 2.0f, 1.0f));
            smr.updateWhenOffscreen = false;

            var mats = new Material[data.slots.Length];
            for (int i = 0; i < data.slots.Length; i++)
                mats[i] = CreateMaterial($"{prefix}_{part.key}", i, data.slots[i], data.uv, part.key == "head");
            smr.sharedMaterials = mats;

            var skinComp = meshGo.AddComponent<Diz.Skinning.Skin>();
            var skinSo = new SerializedObject(skinComp);
            skinSo.FindProperty("_skinnedMeshRenderer").objectReferenceValue = smr;
            skinSo.FindProperty("_bonePaths").arraySize = 0;
            skinSo.FindProperty("_rootBonePath").stringValue = "";
            skinSo.ApplyModifiedPropertiesWithoutUndo();

            var lodComp = root.AddComponent<EFT.Visual.LoddedSkin>();
            var lodSo = new SerializedObject(lodComp);
            var lodsProp = lodSo.FindProperty("_lods");
            lodsProp.arraySize = 1;
            lodsProp.GetArrayElementAtIndex(0).objectReferenceValue = skinComp;
            lodSo.ApplyModifiedPropertiesWithoutUndo();

            string prefabPath = $"{assetsDir}/{prefix}_{part.key}.prefab";
            if (!PrefabUtility.SaveAsPrefabAsset(root, prefabPath))
                throw new IOException("Failed to save prefab: " + prefabPath);
            UnityEngine.Object.DestroyImmediate(root);

            builds.Add(new AssetBundleBuild { assetBundleName = bundleName, assetNames = new[] { prefabPath } });
            buildTargets.Add((bundleName, part.bundleOut));
        }

        // Optional paired fps_exact First-Person Hand bundle on EFT Base Human skeleton
        if (!string.IsNullOrEmpty(spec.handJsonPath) && !string.IsNullOrEmpty(spec.handTemplatePrefab))
        {
            string handJsonFull = ResolveProjectRelativePath(spec.handJsonPath);
            var hData = JsonUtility.FromJson<PartData>(File.ReadAllText(handJsonFull));
            var tpl = AssetDatabase.LoadAssetAtPath<GameObject>(spec.handTemplatePrefab);
            if (!tpl) throw new FileNotFoundException("Missing hand template prefab: " + spec.handTemplatePrefab);

            var root = UnityEngine.Object.Instantiate(tpl);
            root.name = $"{prefix}_hand";
            var smr = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var boneMap = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int bi = 0; bi < smr.bones.Length; bi++)
            {
                if (smr.bones[bi] == null) continue;
                string bn = smr.bones[bi].name;
                boneMap[bn] = bi;
                boneMap[bn.Replace(' ', '_')] = bi;
                boneMap[bn.Replace('_', ' ')] = bi;
            }

            var hMesh = new Mesh { name = $"{prefix}_hand", indexFormat = IndexFormat.UInt32 };
            hMesh.vertices = hData.vertices;
            hMesh.normals = hData.normals;
            hMesh.uv = hData.uv;
            hMesh.bindposes = smr.sharedMesh.bindposes;
            hMesh.boneWeights = hData.weights.Select(w =>
            {
                int Bi(int idx) => idx < w.bones.Length ? boneMap[w.bones[idx]] : 0;
                float Bw(int idx) => idx < w.values.Length ? w.values[idx] : 0f;
                return new BoneWeight
                {
                    boneIndex0 = Bi(0), boneIndex1 = Bi(1), boneIndex2 = Bi(2), boneIndex3 = Bi(3),
                    weight0 = Bw(0), weight1 = Bw(1), weight2 = Bw(2), weight3 = Bw(3),
                };
            }).ToArray();

            hMesh.subMeshCount = hData.slots.Length;
            for (int i = 0; i < hData.slots.Length; i++)
                hMesh.SetTriangles(hData.slots[i].indices, i, false);
            hMesh.RecalculateBounds();
            hMesh.RecalculateTangents();
            SanitizeTangents(hMesh);

            AssetDatabase.CreateAsset(hMesh, $"{assetsDir}/{prefix}_hand_mesh.asset");
            smr.sharedMesh = hMesh;
            smr.localBounds = new Bounds(new Vector3(0f, -15f, 50f), new Vector3(120f, 120f, 120f));
            smr.updateWhenOffscreen = true;
            smr.sharedMaterials = hData.slots.Select((s, i) => CreateMaterial($"{prefix}_hand", i, s, hData.uv, false)).ToArray();

            string handPrefab = $"{assetsDir}/{prefix}_hand.prefab";
            if (!PrefabUtility.SaveAsPrefabAsset(root, handPrefab))
                throw new IOException("Save hand prefab failed");
            UnityEngine.Object.DestroyImmediate(root);

            string handOutRel = string.IsNullOrEmpty(spec.handBundleOut) ? $"{prefix}_fps_exact_hand.bundle" : spec.handBundleOut;
            string handBundleName = Path.GetFileName(handOutRel);
            builds.Add(new AssetBundleBuild { assetBundleName = handBundleName, assetNames = new[] { handPrefab } });
            buildTargets.Add((handBundleName, handOutRel));
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        var manifest = BuildPipeline.BuildAssetBundles(
            outputDir,
            builds.ToArray(),
            BuildAssetBundleOptions.ChunkBasedCompression,
            BuildTarget.StandaloneWindows64);
        if (!manifest) throw new IOException("BuildAssetBundles failed");

        foreach (var t in buildTargets)
        {
            if (manifest.GetAllDependencies(t.bundleName).Length != 0)
                throw new IOException("Unexpected bundle dependency in " + t.bundleName);

            string built = Path.Combine(outputDir, t.bundleName);
            var ab = AssetBundle.LoadFromFile(built);
            if (!ab) throw new IOException("Reload failed: " + built);
            try
            {
                var loaded = ab.LoadAllAssets<GameObject>().Single();
                var smr = loaded.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var skinComp = loaded.GetComponentInChildren<Diz.Skinning.Skin>(true);
                if (!skinComp || smr == null)
                    throw new IOException("Missing Skin/SMR in " + t.bundleName);

                var baked = new Mesh();
                smr.BakeMesh(baked);
                if (baked.vertexCount != smr.sharedMesh.vertexCount)
                    throw new IOException("BakeMesh mismatch in " + t.bundleName);
                UnityEngine.Object.DestroyImmediate(baked);

                foreach (var m in smr.sharedMaterials)
                {
                    if (!m || !m.shader || !m.shader.isSupported)
                        throw new IOException($"Broken shader ({m?.name}) in {t.bundleName}");
                    if (m.FindPass("ShadowCaster") < 0)
                        throw new IOException($"Missing ShadowCaster pass in {t.bundleName}");
                }
                Debug.Log($"[DualRig48982Build OK] {t.bundleName}: verts={smr.sharedMesh.vertexCount}, bones={smr.bones.Length}, mats={smr.sharedMaterials.Length}");
            }
            finally { ab.Unload(true); }

            string dst = Path.Combine(stageBundles, t.relOut.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            File.Copy(built, dst, true);
        }
    }

    private static void SanitizeTangents(Mesh mesh)
    {
        var tangents = mesh.tangents;
        if (tangents == null) return;
        for (int i = 0; i < tangents.Length; i++)
        {
            var t = tangents[i];
            if (float.IsNaN(t.x) || float.IsNaN(t.y) || float.IsNaN(t.z) || float.IsNaN(t.w) ||
                (t.x * t.x + t.y * t.y + t.z * t.z) < 1e-8f)
                tangents[i] = new Vector4(1f, 0f, 0f, 1f);
        }
        mesh.tangents = tangents;
    }

    private static void ApplySpherizedFaceNormals(Mesh mesh)
    {
        if (mesh.subMeshCount == 0) return;
        var faceTris = mesh.GetTriangles(0);
        if (faceTris == null || faceTris.Length == 0) return;
        var verts = mesh.vertices;
        var norms = mesh.normals;
        var faceVerts = new HashSet<int>(faceTris);

        Vector3 center = Vector3.zero;
        foreach (int vi in faceVerts) center += verts[vi];
        center /= Mathf.Max(1, faceVerts.Count);
        center.y -= 0.015f;
        center.z -= 0.02f;

        foreach (int vi in faceVerts)
        {
            Vector3 sph = (verts[vi] - center).normalized;
            norms[vi] = Vector3.Slerp(norms[vi], sph, 0.72f).normalized;
        }
        mesh.normals = norms;
    }
}
