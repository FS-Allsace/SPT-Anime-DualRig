# SKILL: EFT 48982 (SPT 5.0 BE / Unity 6000.5.7f1 / BepInEx 6 IL2CPP) PMX 双骨架角色全自动移植指南

本 Skill 供 AI Agent 读取并全自动执行：将 `.pmx` 二次元角色模型，通过「**裁剪去杂 + 第三人称双骨架原比例重定向 + 第一人称 `fps_exact` 手臂对齐 + Unity `6000.5.7f1` 一体重打包 + `KuroDualRig` (`F11`) 适配**」流程，制作并挂载至 **SPT 5.0 BE (`1.3.5.1.48982`) `RGirl5`**。

---

## 一、核心工程原则（执行前必读）

1. **架构边界**：第三人称必须使用原比例双骨架实时驱动，第一人称必须使用独立对齐 EFT 骨骼的 `fps_exact` 手臂网格。**禁止**将角色强行拉伸蒙皮到单一 EFT 男性骨骼上。
2. **渲染与管线规则（48982 / Unity 6）**：
   - EFT 主渲染为 **Deferred 延迟管线**。必须使用完整实现 `LightMode = Deferred`、`Blend Off`、`ZWrite On`、`RenderType = Opaque` 的着色器（`GFL2Face6000` / `GFL2CharacterMix`），杜绝身体半透明、透过衣服看见后面枪械的问题。
   - **UI 预览 `HBAO` 眼窝阴影**：`48982` 总览（`Camera_inventory`）与服装商界面自带深度空间 `HBAO`，会显著压暗二次元深眼窝模型。配套 `KuroDualRig.dll` 已内置 `DisableUiPreviewHbaoIfNeeded()`（仅关闭 UI 预览相机的 `HBAO_Integrated`/`HBAO_Core`，不影响局内 `HBAO`）。
   - **刘海投影**：`GFL2Face6000.shader` 已在 `ShadowCaster` 对 `_Surface == 1`（头发）执行 `clip(-1)`，保留全部头发同时避免刘海往脸上投黑影。
3. **骨骼数硬上限**：单次绘制骨骼矩阵上限 `256` 根；超出 `240` 根时保留 21 根核心人形骨与 30 根手指骨，其余最末端叶子物理骨自动折叠合并。
4. **第一人称手部防裁剪与防撕裂**：
   - `DualRig48982Build.cs` 已为第一人称 `hand` 设置 **`smr.updateWhenOffscreen = true`** 与 `localBounds`，避免特定角度手部因视锥剔除消失。
   - 短手套延伸只从开口边界环挤出 2 圈手腕袖口并分配 `Palm + Forearm3` 过渡权重，禁止硬拉原有掌根/拇指顶点。

---

## 二、路径约定与环境检查

AI 执行任何步骤前先定位以下逻辑路径（**禁止写入个人绝对路径**）：
- `<PKG_ROOT>`：本 `SKILL.md` 所在版本目录（包含 `01-ModReady/` 和 `02-Tools/`）
- `<PMX_PATH>`：目标角色 `.pmx` 文件路径（需确认贴图文件齐全）
- `<WORK_DIR>`：本次移植工作目录（如 `./work/<char_id>/`）
- `<UNITY_PROJECT>`：**Unity `6000.5.7f1`** 打包工程目录
- `<UNITY_EXE>`：Unity `6000.5.7f1` 可执行文件
- `<GAME_DIR>`：（可选）EFT `1.3.5.1.48982` 根目录（**未获用户许可前不得直接写入**）

前置校验：`python -c "import numpy; print(numpy.__version__)"`，确认 `Unity 6000.5.7f1` 可用且贴图完整。

---

## 三、全自动执行流水线

### Phase 1：PMX 资产体检与预处理
1. **探测材质槽、贴图与关键骨骼**：
   ```powershell
   python -c "import sys; from pathlib import Path; sys.path.insert(0, r'<PKG_ROOT>/02-Tools'); import extract_dual_rig as e; v, m, b = e.parse_pmx(Path(r'<PMX_PATH>')); print('bones:', len(b), 'neck_y:', [x['pos'][1] for x in b if x['jp']=='首']); [print(i, x[0], '|', x[1], '| tris:', len(x[2])//3) for i, x in enumerate(m)]"
   ```
2. **裁剪与补面检查（必要时先导出 `<WORK_DIR>/<char>_Trimmed.pmx`）**：
   - **过滤干扰叠加层**：`EyeShadow`、`目影`、`发影`、`Emotions`、`表情`、`Eyes+`。
   - **图集混装拆分**：若材质按贴图图集命名（如 `Cloth1` / `Cloth2` 横跨头身腿），按主导权重骨骼（`頭` 及其子骨）与空间区间拆成 `Cloth*_Head`、`Cloth*_Arm`（`|x|` 处于大臂外侧，供上装与第一人称手臂共用）、`Cloth*_Upper`、`Cloth*_Lower`。
   - **遮挡挖洞闭合**：若原模型在紧身衣/裙摆/外套下删除了躯干皮肤面片，在裁剪外衣后下摆或开叉处会露空，需按周围皮肤曲率在遮挡区背面补齐一块平滑内缩（约 2–3mm）的过渡皮肤。
3. **编写 `<WORK_DIR>/part_map.json`**：
   归类 `head`、`upper`、`lower`、`body_split`，并确定 `--neck-cut`（略高于 `首` 骨骼）与 `--waist-cut`（贴近 `下半身` 骨骼）。

### Phase 2：提取第三人称双骨架数据
```powershell
python "<PKG_ROOT>/02-Tools/extract_dual_rig.py" `
  --pmx "<PMX_PATH_OR_TRIMMED>" `
  --out "<WORK_DIR>/dual_rig_input" `
  --part-map "<WORK_DIR>/part_map.json" `
  --scale 0 `
  --neck-cut <NECK_Y> `
  --waist-cut <WAIST_Y>
```
注意：`DualRig48982Build.cs` 读取输入目录下的 `head.json`、`upper.json`、`lower.json`、`Skeleton.json`（Windows 下大小写不敏感；若在跨平台环境请确保文件名一致）。

### Phase 3：生成 `fps_exact` 第一人称手臂
```powershell
python "<PKG_ROOT>/02-Tools/fps_hands/build_fps_hands.py" `
  --pmx "<PMX_PATH_OR_TRIMMED>" `
  --out "<WORK_DIR>/fps_hands_work" `
  --part-map "<WORK_DIR>/part_map.json" `
  --neck-cut <NECK_Y> `
  --waist-cut <WAIST_Y> `
  --ref "<PKG_ROOT>/02-Tools/fps_hands/eft_ref_template.json"
```
- 无手套或无需手腕袖口延伸传 `--glove-keyword ""`。
- 图集拆分手臂若在肩部触发 `Upper` 边长检验，可加 `--skip-arm-repair-check`（Dual-Rig 只需 `Body/Hands.json`）。

### Phase 4：Unity `6000.5.7f1` 一体打包与校验
1. **工程准备**：
   - 将 `<PKG_ROOT>/02-Tools/shaders/*` 放入 `<UNITY_PROJECT>/Assets/`。
   - 将 `<PKG_ROOT>/02-Tools/unity_scripts/DualRig48982Build.cs` 放入 `<UNITY_PROJECT>/Assets/Editor/`。
   - 确保工程内有第一人称手臂模板预制体（可在 `<UNITY_PROJECT>/Assets/Templates/` 中配置，由 `handTemplatePrefab` 指定）与角色贴图（`<UNITY_PROJECT>/Assets/<CharId>/Tex/`）。
2. **编写 `<WORK_DIR>/dual_rig_spec.json`**（基于 `dual_rig_spec.template.json`）：
   - `handJsonPath`：指向 `<WORK_DIR>/fps_hands_work/eft_rebind_input/Body/Hands.json`
   - `handTemplatePrefab`：指向第一人称模板 `.prefab`
   - `handBundleOut`：`"<char>_fps_exact_48982_hand.bundle"`
   - **发色保护（关键）**：非卡萝银粉挑染调色角色，在 `Hair*` 规则中务必设 **`"hairColorize": 0.0`**。
   - 布料/薄片设 `"twoSided": true`，带透明通道的 `*_da.png` 设 `"cutoff": 0.35`。
3. **运行 Unity `6000.5.7f1` 打包**：
   ```powershell
   $env:DUAL_RIG_SPEC = "<WORK_DIR>/dual_rig_spec.json"
   $p = Start-Process -FilePath "<UNITY_EXE>" -ArgumentList @(
       "-batchmode", "-quit",
       "-projectPath", "<UNITY_PROJECT>",
       "-executeMethod", "DualRig48982Build.Build",
       "-logFile", "<WORK_DIR>/unity_6000_build.log"
   ) -Wait -PassThru -NoNewWindow
   if ($p.ExitCode -ne 0) { throw "Unity build failed: $($p.ExitCode)" }
   ```
   确认日志中 `head`、`upper`、`lower`、`hand` 共 4 个 `[DualRig48982Build OK]` 均通过 `BakeMesh` 与 `ShadowCaster` Pass 校验。

### Phase 5：`RGirl5` 配置、`F11` 预设与存档解锁
1. 部署前确认无 `EscapeFromTarkov` / `SPT.Server` 进程运行并先备份目标文件。
2. 复制 4 个 `.bundle` 到 `RGirl5/bundles/`（头部放 `bundles/heads/`），将唯一 24 位十六进制 ID 合并入 `bundles.json`、`db/CustomHeads/AS_Heads.json`、`db/CustomClothing/AS_Clothes.json`。
3. **适配 `F11` 预设**：在 `BepInEx/config/KuroDualRig.Profiles.json` 写入 `<char_rig_id>` 初始参数（对应 `rigTag` 去掉 `rig_` 前缀）。
4. **必须解锁存档（防 `DEFAULT_VALUE`）**：将新服装上下装 `suiteId` 加入玩家存档 `SPT_Runtime/user/profiles/<profile_id>.json` 的 `customisationUnlocks` 数组（`{"id": "<suiteId>", "source": "unlockedInGame", "type": "suite"}`），否则总览界面的服装栏会显示 `DEFAULT_VALUE`。

---

## 四、通用排障与重编说明

- **常见排障**：
  - 特定角度第一人称手部消失 → 确认 `DualRig48982Build.cs` 已设置 `smr.updateWhenOffscreen = true`。
  - 身体/手指拉伸或破面 → 排查 `D` 骨映射、短手套是否改用边界环挤出、原模躯干挖洞是否补面、布料是否开启 `twoSided: true`。
  - 总览/服装商界面脸部眼窝发暗 → 确认已部署新版 `48982` `KuroDualRig.dll`（带 `DisableUiPreviewHbaoIfNeeded()`）及新版 `GFL2Face6000.shader`。
- **重编 `48982` IL2CPP 插件（仅改 C# 时）**：
  ```powershell
  & "<PKG_ROOT>/02-Tools/plugin_src/Build48982.ps1" -GameDir "<EFT_48982_ROOT>"
  ```
