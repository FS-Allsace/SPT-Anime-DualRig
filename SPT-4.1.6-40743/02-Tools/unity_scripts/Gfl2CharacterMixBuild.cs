using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Unified data-driven builder for GFL2 character 4-slot EFT bundles (SPT/GFL2/Face 6000 + Character Mix 6000).
/// Reads spec paths from GFL2_SPEC_PATHS (';' separated) or Assets/Gfl2BuildQueue.txt so multiple characters
/// can be built in a single Unity batchmode startup.
/// </summary>
public static class Gfl2CharacterMixBuild
{
    private const string FaceShaderName = "SPT/GFL2/Face 6000";
    private const string BodyShaderName = "SPT/GFL2/Character Mix 6000";

    [Serializable] private class WeightDef { public string[] bones; public float[] values; }
    [Serializable] private class SlotDef { public string name; public string texture; public int[] indices; }

    [Serializable]
    private class BodyData
    {
        public Vector3[] vertices, normals;
        public Vector2[] uv;
        public WeightDef[] weights;
        public SlotDef[] slots;
    }

    [Serializable]
    private class HeadData
    {
        public Vector3[] vertices, normals;
        public Vector2[] uv;
        public float[] neckWeights;
        public SlotDef[] slots;
    }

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
    private class BuildSpec
    {
        public string character;
        public string assetFolder;
        public string outputDir;
        public string bundlePrefix;
        public string prefabRootPrefix;
        public string stageBundlesDir;
        public SlotRule[] rules;
    }

    public static void BuildAll()
    {
        string envSpecs = Environment.GetEnvironmentVariable("GFL2_SPEC_PATHS");
        List<string> specPaths;
        if (!string.IsNullOrWhiteSpace(envSpecs))
        {
            specPaths = envSpecs.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .ToList();
        }
        else
        {
            string qPath = "Assets/Gfl2BuildQueue.txt";
            if (!File.Exists(qPath))
                throw new IOException("Neither GFL2_SPEC_PATHS nor Assets/Gfl2BuildQueue.txt was provided.");
            specPaths = File.ReadAllLines(qPath)
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrEmpty(l) && !l.StartsWith("#"))
                .ToList();
        }

        var faceShader = LoadAndVerifyShader("Assets/GFL2Face6000.shader", FaceShaderName);
        var bodyShaderPath = Environment.GetEnvironmentVariable("GFL2_BODY_SHADER_PATH");
        if (string.IsNullOrEmpty(bodyShaderPath)) bodyShaderPath = "Assets/GFL2CharacterMix.shader";
        var bodyShaderName = Environment.GetEnvironmentVariable("GFL2_BODY_SHADER_NAME");
        if (string.IsNullOrEmpty(bodyShaderName)) bodyShaderName = BodyShaderName;
        var bodyShader = LoadAndVerifyShader(bodyShaderPath, bodyShaderName);

        foreach (string specPath in specPaths)
        {
            BuildCharacter(specPath, faceShader, bodyShader);
        }

        Debug.Log($"[Gfl2CharacterMixBuild] Completed all {specPaths.Count} character spec(s).");
    }

    private static Color ToColor(float[] c, Color fallback)
    {
        if (c == null || c.Length < 3) return fallback;
        return new Color(c[0], c[1], c[2], c.Length >= 4 ? c[3] : 1f);
    }

    private static void BuildCharacter(string specPath, Shader faceShader, Shader bodyShader)
    {
        if (!File.Exists(specPath))
            throw new FileNotFoundException("Missing build_spec.json", specPath);

        var spec = JsonUtility.FromJson<BuildSpec>(File.ReadAllText(specPath));
        string inputDir = Path.GetDirectoryName(specPath);
        string assetsDir = spec.assetFolder;
        string texAssetsDir = $"{assetsDir}/Tex";
        string outputDir = spec.outputDir;
        string prefix = spec.bundlePrefix;
        string rootPrefix = spec.prefabRootPrefix;
        string stageBundles = spec.stageBundlesDir;

        var ruleMap = spec.rules.ToDictionary(r => r.slotName, r => r, StringComparer.Ordinal);

        if (Directory.Exists(assetsDir)) Directory.Delete(assetsDir, true);
        if (Directory.Exists(outputDir)) Directory.Delete(outputDir, true);
        Directory.CreateDirectory(assetsDir);
        Directory.CreateDirectory(texAssetsDir);
        Directory.CreateDirectory(outputDir);

        foreach (string file in Directory.GetFiles(Path.Combine(inputDir, "Tex")))
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".png" || ext == ".bmp")
                File.Copy(file, Path.Combine(texAssetsDir, Path.GetFileName(file)), true);
        }
        AssetDatabase.Refresh();

        var texCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        Texture2D LoadTex(string fileName, bool normalMap = false, bool sRGB = true, bool clamp = false)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            string key = $"{fileName}|{normalMap}|{sRGB}|{clamp}";
            if (texCache.TryGetValue(key, out var cached)) return cached;
            string assetPath = $"{texAssetsDir}/{fileName}";
            if (!File.Exists(assetPath))
                throw new IOException($"[{spec.character}] Missing texture file: {assetPath}");
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var imp = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            bool dirty = false;
            var targetType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != targetType) { imp.textureType = targetType; dirty = true; }
            if (imp.sRGBTexture != sRGB) { imp.sRGBTexture = sRGB; dirty = true; }
            var wrap = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            if (imp.wrapMode != wrap) { imp.wrapMode = wrap; dirty = true; }
            if (imp.alphaSource != TextureImporterAlphaSource.FromInput) { imp.alphaSource = TextureImporterAlphaSource.FromInput; dirty = true; }
            if (dirty) imp.SaveAndReimport();
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (!tex) throw new IOException($"[{spec.character}] Failed to load texture: {assetPath}");
            texCache[key] = tex;
            return tex;
        }

        Material CreateSlotMaterial(SlotDef slot, Vector2[] uvs, bool isHead, int index, string key)
        {
            if (!ruleMap.TryGetValue(slot.name, out var rule))
                throw new IOException($"[{spec.character}] No shader rule defined for slot '{slot.name}'");

            var mat = new Material(isHead ? faceShader : bodyShader) { name = $"{key}_{index}_{slot.name}" };
            mat.mainTexture = LoadTex(slot.texture, normalMap: false, sRGB: true);
            mat.SetFloat("_Surface", rule.surface);
            mat.SetFloat("_Cull", rule.twoSided ? (float)CullMode.Off : (float)CullMode.Back);
            mat.SetFloat("_Cutoff", rule.cutoff);
            mat.SetOverrideTag("RenderType", "Opaque");
            mat.renderQueue = rule.cutoff > 0.001f ? (int)RenderQueue.AlphaTest : (int)RenderQueue.Geometry;

            bool isSkin = rule.surface < 0.5f;
            mat.SetFloat("_UseGIFlatten", isSkin ? 1.0f : 0.85f);

            if (isHead && Math.Abs(rule.surface - 3f) < 0.25f) // Iris
            {
                var uv = slot.indices.Select(vi => uvs[vi]).ToArray();
                float minU = uv.Min(p => p.x), maxU = uv.Max(p => p.x);
                float minV = uv.Min(p => p.y), maxV = uv.Max(p => p.y);
                mat.SetVector("_IrisUv", new Vector4(minU, minV, 1f / Mathf.Max(maxU - minU, 0.001f), 1f / Mathf.Max(maxV - minV, 0.001f)));
                mat.SetFloat("_VepleyHead", 1f);
            }

            if (isHead && Math.Abs(rule.surface - 1f) < 0.25f) // Hair
            {
                if (!string.IsNullOrEmpty(rule.hairSpecMap))
                {
                    mat.SetTexture("_HairSpecTex", LoadTex(rule.hairSpecMap, normalMap: false, sRGB: false));
                    mat.SetFloat("_HasHairSpec", 1f);
                }
                mat.SetFloat("_HairColorize", rule.hairColorize);
            }

            if (!string.IsNullOrEmpty(rule.bumpMap))
            {
                mat.SetTexture("_BumpMap", LoadTex(rule.bumpMap, normalMap: true, sRGB: false));
                mat.SetFloat("_HasBump", 1f);
                mat.SetFloat("_BumpScale", rule.bumpScale > 0f ? rule.bumpScale : 0.5f);
            }

            if (!string.IsNullOrEmpty(rule.rmoMap))
            {
                mat.SetTexture("_RMO", LoadTex(rule.rmoMap, normalMap: false, sRGB: false));
                mat.SetFloat("_HasRMO", 1f);
            }

            if (!isHead && !string.IsNullOrEmpty(rule.matcapMap))
            {
                mat.SetTexture("_MatcapTex", LoadTex(rule.matcapMap, normalMap: false, sRGB: true, clamp: true));
                mat.SetFloat("_HasMatcap", 1f);
                mat.SetFloat("_MatcapIntensity", rule.matcapIntensity);
            }

            if (!isHead && Math.Abs(rule.surface - 6f) < 0.25f) // Stocking / sheer mesh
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

        var builds = new List<AssetBundleBuild>();
        var templates = new Dictionary<string, (string prefabPath, string bundleName, string relOut)>
        {
            ["head"] = ("Assets/KuroOriginalHead/KuroHead.prefab", $"{prefix}_head.bundle", $"heads/{prefix}_head.bundle"),
            ["upper"] = ("Assets/KuroOriginalBody/KuroDressUpper.prefab", $"{prefix}_upper.bundle", $"{prefix}_upper.bundle"),
            ["lower"] = ("Assets/KuroOriginalBody/KuroDressLower.prefab", $"{prefix}_lower.bundle", $"{prefix}_lower.bundle"),
            ["hand"] = ("Assets/KuroOriginalBody/KuroDressHands.prefab", $"{prefix}_hand.bundle", $"{prefix}_hand.bundle"),
        };

        // 1. Head
        {
            string key = $"{prefix}_head";
            var data = JsonUtility.FromJson<HeadData>(File.ReadAllText(Path.Combine(inputDir, "Head", "mesh.json")));
            var tpl = AssetDatabase.LoadAssetAtPath<GameObject>(templates["head"].prefabPath);
            var root = UnityEngine.Object.Instantiate(tpl);
            root.name = $"{rootPrefix}Head";

            var smr = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
            int headIdx = Array.FindIndex(smr.bones, b => b && b.name == "Base HumanHead");
            int neckIdx = Array.FindIndex(smr.bones, b => b && b.name == "Base HumanNeck");
            if (headIdx < 0 || neckIdx < 0) throw new IOException("Head/Neck bones missing in Head template");

            var mesh = new Mesh { name = key, indexFormat = IndexFormat.UInt32 };
            mesh.vertices = data.vertices;
            mesh.normals = data.normals;
            mesh.uv = data.uv;
            mesh.bindposes = smr.sharedMesh.bindposes;
            mesh.boneWeights = data.neckWeights.Select(w => new BoneWeight
            {
                boneIndex0 = w > 0.5f ? neckIdx : headIdx,
                weight0 = Mathf.Max(w, 1f - w),
                boneIndex1 = w > 0.5f ? headIdx : neckIdx,
                weight1 = Mathf.Min(w, 1f - w),
            }).ToArray();

            mesh.subMeshCount = data.slots.Length;
            for (int i = 0; i < data.slots.Length; i++)
            {
                bool skip = data.slots[i].name == "Eyes+" || data.slots[i].name == "EyeShadow";
                mesh.SetTriangles(skip ? Array.Empty<int>() : data.slots[i].indices, i, false);
            }
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            SanitizeTangents(mesh);
            ApplySpherizedFaceNormals(mesh, data.slots);

            AssetDatabase.CreateAsset(mesh, $"{assetsDir}/{key}_mesh.asset");
            smr.sharedMesh = mesh;
            smr.sharedMaterials = data.slots.Select((s, i) => CreateSlotMaterial(s, data.uv, true, i, key)).ToArray();

            string prefabPath = $"{assetsDir}/{key}.prefab";
            if (!PrefabUtility.SaveAsPrefabAsset(root, prefabPath)) throw new IOException("Save prefab failed: " + prefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            builds.Add(new AssetBundleBuild { assetBundleName = templates["head"].bundleName, assetNames = new[] { prefabPath } });
        }

        // 2. Upper / Lower / Hand
        foreach (var part in new[] { ("upper", "Upper.json"), ("lower", "Lower.json"), ("hand", "Hands.json") })
        {
            string pkey = part.Item1;
            string key = $"{prefix}_{pkey}";
            var data = JsonUtility.FromJson<BodyData>(File.ReadAllText(Path.Combine(inputDir, "Body", part.Item2)));
            var tpl = AssetDatabase.LoadAssetAtPath<GameObject>(templates[pkey].prefabPath);
            var root = UnityEngine.Object.Instantiate(tpl);
            root.name = $"{rootPrefix}_{pkey}";

            var smr = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var boneMap = smr.bones.Select((t, i) => (t.name, i)).ToDictionary(x => x.name, x => x.i);

            var mesh = new Mesh { name = key, indexFormat = IndexFormat.UInt32 };
            mesh.vertices = data.vertices;
            mesh.normals = data.normals;
            mesh.uv = data.uv;
            mesh.bindposes = smr.sharedMesh.bindposes;
            mesh.boneWeights = data.weights.Select(w =>
            {
                int Bi(int idx) => idx < w.bones.Length ? boneMap[w.bones[idx]] : 0;
                float Bw(int idx) => idx < w.values.Length ? w.values[idx] : 0f;
                return new BoneWeight
                {
                    boneIndex0 = Bi(0), boneIndex1 = Bi(1), boneIndex2 = Bi(2), boneIndex3 = Bi(3),
                    weight0 = Bw(0), weight1 = Bw(1), weight2 = Bw(2), weight3 = Bw(3),
                };
            }).ToArray();

            mesh.subMeshCount = data.slots.Length;
            for (int i = 0; i < data.slots.Length; i++)
                mesh.SetTriangles(data.slots[i].indices, i, false);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            SanitizeTangents(mesh);

            AssetDatabase.CreateAsset(mesh, $"{assetsDir}/{key}_mesh.asset");
            smr.sharedMesh = mesh;
            if (pkey == "hand")
            {
                smr.localBounds = new Bounds(new Vector3(0f, -15f, 50f), new Vector3(120f, 120f, 120f));
                smr.updateWhenOffscreen = true;
            }
            smr.sharedMaterials = data.slots.Select((s, i) => CreateSlotMaterial(s, data.uv, false, i, key)).ToArray();

            if (pkey != "lower")
                AuditHandDeformation(smr, $"{spec.character}/{pkey}");

            string prefabPath = $"{assetsDir}/{key}.prefab";
            if (!PrefabUtility.SaveAsPrefabAsset(root, prefabPath)) throw new IOException("Save prefab failed: " + prefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            builds.Add(new AssetBundleBuild { assetBundleName = templates[pkey].bundleName, assetNames = new[] { prefabPath } });
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        var manifest = BuildPipeline.BuildAssetBundles(
            outputDir,
            builds.ToArray(),
            BuildAssetBundleOptions.ChunkBasedCompression,
            BuildTarget.StandaloneWindows64);
        if (!manifest) throw new IOException($"BuildAssetBundles failed for {spec.character}");

        Directory.CreateDirectory(stageBundles);
        Directory.CreateDirectory(Path.Combine(stageBundles, "heads"));

        foreach (var kv in templates)
        {
            string bundleName = kv.Value.bundleName;
            if (manifest.GetAllDependencies(bundleName).Length != 0)
                throw new IOException("Unexpected dependency in " + bundleName);

            string builtPath = Path.Combine(outputDir, bundleName);
            var ab = AssetBundle.LoadFromFile(builtPath);
            if (!ab) throw new IOException("Reload failed: " + builtPath);
            try
            {
                var loaded = ab.LoadAllAssets<GameObject>().Single();
                var smr = loaded.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var skinComp = loaded.GetComponentInChildren<Diz.Skinning.Skin>(true);
                if (!skinComp || (kv.Key != "hand" && !loaded.GetComponentInChildren<EFT.Visual.LoddedSkin>(true)) ||
                    new SerializedObject(skinComp).FindProperty("_skinnedMeshRenderer").objectReferenceValue != smr)
                    throw new IOException("Missing EFT skin component binding in " + bundleName);

                var baked = new Mesh();
                smr.BakeMesh(baked);
                if (baked.vertexCount != smr.sharedMesh.vertexCount)
                    throw new IOException("BakeMesh count mismatch in " + bundleName);
                UnityEngine.Object.DestroyImmediate(baked);

                foreach (var m in smr.sharedMaterials)
                {
                    if (!m || !m.mainTexture || !m.shader || !m.shader.isSupported)
                        throw new IOException($"Broken material/shader ({m?.name}) in {bundleName}");
                    if (m.renderQueue > (int)RenderQueue.AlphaTest)
                        throw new IOException($"Invalid queue {m.renderQueue} in {bundleName}");
                    if (m.FindPass("ShadowCaster") < 0)
                        throw new IOException("Missing ShadowCaster pass in " + bundleName);
                }

                Debug.Log($"[Gfl2CharacterMixBuild OK] {spec.character} -> {kv.Value.relOut}: verts={smr.sharedMesh.vertexCount}, bones={smr.bones.Length}, mats={smr.sharedMaterials.Length}");
            }
            finally { ab.Unload(true); }

            string dst = Path.Combine(stageBundles, kv.Value.relOut.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            File.Copy(builtPath, dst, true);
        }
    }

    private static Shader LoadAndVerifyShader(string path, string name)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var shader = Shader.Find(name);
        if (!shader || !shader.isSupported) throw new IOException("Shader unavailable: " + name);
        foreach (var msg in ShaderUtil.GetShaderMessages(shader))
        {
            if (msg.severity == ShaderCompilerMessageSeverity.Error)
                throw new IOException($"Shader error in {name} line {msg.line}: {msg.message}");
        }
        return shader;
    }

    private static void ApplySpherizedFaceNormals(Mesh mesh, SlotDef[] slots)
    {
        int faceIdx = Array.FindIndex(slots, s => s.name == "Face");
        if (faceIdx < 0) return;
        var verts = mesh.vertices;
        var norms = mesh.normals;
        var faceVerts = new HashSet<int>(mesh.GetTriangles(faceIdx));
        var sharedVerts = new HashSet<int>();
        for (int sm = 0; sm < mesh.subMeshCount; sm++)
        {
            if (sm == faceIdx) continue;
            foreach (int vi in mesh.GetTriangles(sm))
                if (faceVerts.Contains(vi)) sharedVerts.Add(vi);
        }

        Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        Vector3 avgNormal = Vector3.zero;
        foreach (int vi in faceVerts)
        {
            min = Vector3.Min(min, verts[vi]);
            max = Vector3.Max(max, verts[vi]);
            avgNormal += norms[vi];
        }
        avgNormal = avgNormal.sqrMagnitude > 1e-6f ? avgNormal.normalized : Vector3.forward;
        Vector3 center = (min + max) * 0.5f;
        float depth = Mathf.Abs(Vector3.Dot(max - min, avgNormal));
        Vector3 sphereCenter = center - avgNormal * (depth * 0.42f);

        foreach (int vi in faceVerts)
        {
            if (sharedVerts.Contains(vi)) continue;
            Vector3 radial = verts[vi] - sphereCenter;
            if (radial.sqrMagnitude < 1e-8f) continue;
            norms[vi] = Vector3.Slerp(norms[vi].normalized, radial.normalized, 0.78f).normalized;
        }
        mesh.normals = norms;
    }

    private static void SanitizeTangents(Mesh mesh)
    {
        var tans = mesh.tangents;
        var norms = mesh.normals;
        for (int vi = 0; vi < tans.Length; vi++)
        {
            Vector3 tv = new Vector3(tans[vi].x, tans[vi].y, tans[vi].z);
            if (tv.sqrMagnitude < 1e-6f)
            {
                Vector3 n = (norms != null && norms.Length == mesh.vertexCount && norms[vi].sqrMagnitude > 1e-6f)
                    ? norms[vi].normalized : Vector3.up;
                Vector3 ortho = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                tans[vi] = new Vector4(ortho.x, ortho.y, ortho.z, 1f);
            }
        }
        mesh.tangents = tans;
    }

    internal static void AuditHandDeformation(SkinnedMeshRenderer skin, string label)
    {
        var fingers = skin.bones.Where(t => t && (t.name.Contains("Digit") || t.name.EndsWith("Palm"))).ToArray();
        var initial = fingers.Select(t => t.localRotation).ToArray();
        var baseMesh = new Mesh();
        var flexMesh = new Mesh();
        skin.BakeMesh(baseMesh);
        try
        {
            foreach (var bone in fingers)
                bone.localRotation *= Quaternion.Euler(bone.name.EndsWith("Palm") ? 12 : 18, 0, 0);
            skin.BakeMesh(flexMesh);
            var a = baseMesh.vertices;
            var b = flexMesh.vertices;
            var weights = skin.sharedMesh.boneWeights;
            var geometry = skin.sharedMesh;
            int spikes = 0;
            for (int slot = 0; slot < geometry.subMeshCount; slot++)
            {
                var indices = geometry.GetIndices(slot);
                for (int i = 0; i < indices.Length; i += 3)
                    for (int j = 0; j < 3; j++)
                    {
                        int u = indices[i + j], v = indices[i + (j + 1) % 3];
                        if (!fingers.Contains(skin.bones[weights[u].boneIndex0]) &&
                            !fingers.Contains(skin.bones[weights[v].boneIndex0])) continue;
                        float start = Vector3.Distance(a[u], a[v]);
                        float end = Vector3.Distance(b[u], b[v]);
                        if (!float.IsFinite(start) || !float.IsFinite(end) || (end > 1.8f && end > start * 3f))
                            spikes++;
                    }
            }
            Debug.Log($"[Gfl2CharacterMixBuild] {label} hand flex audit spikes={spikes}");
            if (spikes > 0) throw new IOException($"{label} hand flex audit failed ({spikes} spikes)");
        }
        finally
        {
            for (int i = 0; i < fingers.Length; i++) fingers[i].localRotation = initial[i];
            UnityEngine.Object.DestroyImmediate(baseMesh);
            UnityEngine.Object.DestroyImmediate(flexMesh);
        }
    }
}
