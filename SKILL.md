# SKILL: EFT (SPT 4.1.6 / 40743) PMX 双骨架角色全自动移植指南

本 Skill 供 AI Agent 读取并全自动执行：将用户从**模之屋**等渠道下载的 `.pmx` 二次元角色模型，通过「第三人称双骨架原比例重定向 + 第一人称 `fps_exact` 手臂对齐 + Unity 2022.3.43f1 打包」流程，制作成可直接导入 SPT 4.1.6 (`0.16.9.5.40743`) `Rgirl-AS` 的角色包。

> **重要边界**：本流程只使用双骨架重定向 + `fps_exact` 第一人称手臂方案，**严禁**回退或混入旧版单骨架全身强行对齐逻辑。

---

## 一、路径约定与变量说明（禁止写死个人绝对路径）

本发布包内所有脚本均采用**相对路径 / CLI 参数 / 环境变量**设计。AI 在执行任何步骤前，应先确定以下 6 个逻辑路径（全部由当前工作区动态解析）：

| 逻辑名称 | 含义 | 获取/约定方式 |
|---|---|---|
| `<PKG_ROOT>` | 本发布包根目录（含 `README.md`、`SKILL.md`、`01-ModReady/`、`02-Tools/`） | 由当前 `SKILL.md` 所在目录动态定位 |
| `<PMX_PATH>` | 用户提供的目标 `.pmx` 文件路径 | 用户指定；贴图通常在其同级或 `Textures/` 子目录 |
| `<WORK_DIR>` | 本次角色移植的临时工作目录（如 `./work/<char_id>/`） | 放在用户工作区下，不污染 `<PKG_ROOT>` |
| `<UNITY_PROJECT>` | Unity `2022.3.43f1` 打包工程根目录 | 若用户已有工程则复用，否则新建空白工程并放入所需文件 |
| `<UNITY_EXE>` | `Unity.exe` 可执行文件（必须为 `2022.3.43f1`） | 自动探测常见安装目录或请用户提供 |
| `<GAME_DIR>` | （可选）用户 EFT `0.16.9.5.40743` 游戏根目录 | 可通过 `$env:EFT_40743_DIR` 或用户指定；**未获用户同意前不得直接写入** |

---

## 二、前置检查（执行前必做）

1. 检查 Python 与 `numpy`：
   ```powershell
   python -c "import numpy; print(numpy.__version__)"
   ```
2. 检查 Unity `2022.3.43f1` 路径是否存在。
3. 检查 `<PMX_PATH>` 是否存在，并确认其贴图目录（读取 `.pmx` 内引用的贴图文件名，核对磁盘文件是否齐全）。

---

## 三、全自动执行流水线

### Phase 1：解析 PMX 材质槽并生成分部位映射
运行一小段 Python 探测 `.pmx` 的所有材质名称与贴图文件名：
```powershell
python -c "import sys; from pathlib import Path; sys.path.insert(0, r'<PKG_ROOT>/02-Tools'); import extract_dual_rig as e; _, mats, _ = e.parse_pmx(Path(r'<PMX_PATH>')); [print(i, m[0], '|', m[1], '| tris:', len(m[2])//3) for i, m in enumerate(mats)]"
```
根据输出，在 `<WORK_DIR>/part_map.json` 中将全部有效材质分类（**保留完整服饰、裙摆、外套、发饰**，仅剔除 `NoShoes/Hide` 等明显互为替换的隐藏冲突网格及 `Emotions` 表情遮罩）：
```json
{
  "head": ["Face", "UpperTeeth", "LowerTeeth", "Tongue", "Brows", "Lashes", "EyeWhite", "EyesL", "EyesR", "EyeShadow", "HairA", "HairB"],
  "upper": ["Cth1-Top", "Cth1-Glove", "Cth1-JacketBase", "Cth1-JacketSleeve"],
  "lower": ["Feet(Shoes)", "ToeNails", "Cth5-Socks", "Cth2-Panties", "Cth2-Shoes", "Cth2-SkirtRibbon", "Cth2-OutSkirt", "Cth2-InSkirt"],
  "body_split": ["BodySkin", "BodySkin(Hide)"]
}
```
> 若身体切分高度（`--neck-cut` 默认 `17.60`，`--waist-cut` 默认 `14.15`，单位为 PMX 坐标）不适合该角色，可根据 PMX 顶点 Y 分布微调这两个参数。

### Phase 2：提取第三人称双骨架数据
执行：
```powershell
python "<PKG_ROOT>/02-Tools/extract_dual_rig.py" `
  --pmx "<PMX_PATH>" `
  --out "<WORK_DIR>/dual_rig_input" `
  --part-map "<WORK_DIR>/part_map.json"
```
产物校验：确认 `<WORK_DIR>/dual_rig_input/` 下生成了 `Head.json`、`Upper.json`、`Lower.json`、`Skeleton.json`，且 `Skeleton.json` 包含主要人型骨骼（`Kuro_Pelvis`, `Kuro_Spine1`, `Kuro_Head`, `Kuro_LUpperarm` 等）。

### Phase 3：生成 `fps_exact` 第一人称手臂
执行：
```powershell
python "<PKG_ROOT>/02-Tools/fps_hands/build_fps_hands.py" `
  --pmx "<PMX_PATH>" `
  --out "<WORK_DIR>/fps_hands_input" `
  --ref "<PKG_ROOT>/02-Tools/fps_hands/eft_ref_template.json"
```
产物校验：确认生成 `<WORK_DIR>/fps_hands_input/Body/Hands.json` 及贴图。
> 若新角色的第一人称不需要手套袖口延伸（或手套材质名不含 `Glove`），可通过 `--glove-keyword` 指定或设为不存在的关键字跳过袖口延伸。

### Phase 4：配置 Unity 2022.3.43f1 工程并打包 `.bundle`

1. **准备 Unity 工程 `<UNITY_PROJECT>`**：
   - 将 `<PKG_ROOT>/02-Tools/shaders/*`（`GFL2CharacterMix.shader`、`GFL2Face6000.shader`、`Gfl2SoftShadow.cginc`）复制到 `<UNITY_PROJECT>/Assets/`。
   - 将 `<PKG_ROOT>/02-Tools/unity_scripts/DualRig40743Build.cs`（以及如需重新打包第一人称手臂则带上 `Gfl2CharacterMixBuild.cs`）复制到 `<UNITY_PROJECT>/Assets/Editor/`。
   - 将游戏目录中的 `Diz.Skinning.Skin` / `EFT.Visual.LoddedSkin` 所在程序集（或模板预制体所需脚本引用）确保在 Unity 工程中可用。
   - 将角色贴图复制到 `<UNITY_PROJECT>/Assets/<CharId>/Tex/`。
2. **生成 `<WORK_DIR>/dual_rig_spec.json`**：
   基于 `<PKG_ROOT>/02-Tools/dual_rig_spec.template.json` 为每个材质槽填入对应规则：
   - `surface: 0` = 皮肤（`Face`、`BodySkin`、`Feet`）
   - `surface: 1` = 头发（`HairA`、`HairB`，可配 `hairSpecMap` 与 `hairColorize: 1.0`）
   - `surface: 2` = 眼白（`EyeWhite`）
   - `surface: 3` = 虹膜（`EyesL`、`EyesR`）
   - `surface: 4` = 眉毛/睫毛/透明饰品（`Brows`、`Lashes`，`twoSided: true`, `cutoff: 0.25`）
   - `surface: 5` = 常规布料/金属/塑料（`twoSided: true`，带透明通道的 `*_da.png` 设 `cutoff: 0.35`）
   - `surface: 6` = 丝袜半透质感（`stockingSheer: 0.45`, `stockingFalloffPower: 1.95`）
   - **重要**：`spec.json` 中的 `inputDir`、`stageBundles` 尽量使用**相对 `<UNITY_PROJECT>` 的路径**，或由本次命令临时传入，不要把个人机器路径提交进通用模板。
3. **运行 Unity 批处理打包**：
   ```powershell
   $env:DUAL_RIG_SPEC = "<WORK_DIR>/dual_rig_spec.json"
   $p = Start-Process -FilePath "<UNITY_EXE>" -ArgumentList @(
       "-batchmode", "-nographics", "-quit",
       "-projectPath", "<UNITY_PROJECT>",
       "-executeMethod", "DualRig40743Build.Build",
       "-logFile", "<WORK_DIR>/unity_build.log"
   ) -Wait -PassThru -NoNewWindow
   if ($p.ExitCode -ne 0) { throw "Unity build failed: $($p.ExitCode)" }
   ```
   确认 `<WORK_DIR>/stage/bundles/` 下生成：
   - `heads/<prefix>_head.bundle`
   - `<prefix>_upper.bundle`
   - `<prefix>_lower.bundle`
   以及第一人称手臂 `<prefix>_hand.bundle`（可复用已打包的 `kuro_dress_fps_exact_hand.bundle` 或用 `Gfl2CharacterMixBuild.BuildAll` 打包新角色手臂）。

### Phase 5：输出 `Rgirl-AS` 配置片段与交付
1. 为新角色分配一组唯一的 24 位十六进制 ID（例如 `692d7500e1f2a3b4c5d69001` ~ `9008`），生成：
   - `AS_Heads.append.json`
   - `AS_Clothes.append.json`
   - `bundles.append.json`
2. 确认无硬编码个人路径残留，整理交付目录：
   - `BepInEx/plugins/KuroDualRig/KuroDualRig.dll`（直接取自 `<PKG_ROOT>/01-ModReady/BepInEx/plugins/KuroDualRig/KuroDualRig.dll`）
   - 新角色 `.bundle` 与 `Rgirl-AS` 配置片段
3. 提示用户：
   - 若用户要求你直接部署，先征得确认后再复制到 `<GAME_DIR>`；
   - 告知用户进游戏后在藏身处按 **`F11`** 即可实时调整身高（`RigScale`）、接地高度（`GroundOffsetCm`）、肩宽/肩高（`ShoulderWidthCm` / `ShoulderHeightCm`）以及双手握枪姿态并自动保存。

---

## 四、（可选）重新编译 `KuroDualRig.dll` 插件
仅当修改了 C# 源码时才需要执行：
```powershell
& "<PKG_ROOT>/02-Tools/plugin_src/Build40743.ps1" -GameDir "<GAME_DIR>"
```
（也可设置 `$env:EFT_40743_DIR = "<GAME_DIR>"` 后直接运行 `Build40743.ps1`。）
