# SKILL: EFT (SPT 4.1.6 / 40743) PMX 双骨架角色全自动移植指南

本 Skill 供 AI Agent 读取并全自动执行：将 `.pmx` 二次元角色模型，通过「**裁剪去杂 + 第三人称双骨架原比例重定向 + 第一人称 `fps_exact` 手臂对齐 + Unity `2022.3.43f1` 重打包**」流程，制作成可直接挂载至 **SPT 4.1.6 (`0.16.9.5.40743`) `Rgirl-AS`** 的角色包。

---

## 一、核心工程原则（执行前必读）

1. **架构边界**：第三人称必须使用原比例双骨架实时驱动，第一人称必须使用独立对齐 EFT 骨骼的 `fps_exact` 手臂网格。**禁止**将角色强行拉伸蒙皮到单一 EFT 男性骨骼上，以免导致肩宽失真、身高畸变和关节撕裂。
2. **渲染不透视原则**：EFT 主渲染流程为 **Deferred 延迟管线**。所有主体角色与服装材质必须使用完整实现 `LightMode = Deferred`、`Blend Off`、`ZWrite On`、`RenderType = Opaque` 的着色器（`GFL2Face6000` / `GFL2CharacterMix`）；带透明镂空纹理仅允许走 `AlphaTest`（`clip`），禁止走半透明队列，否则会出现角色身体半透明、透过身体看到背后枪械的问题。
3. **骨骼数硬上限原则**：Unity GPU 蒙皮及游戏着色器对单次绘制骨骼矩阵数存在 `256` 根上限。导出骨骼时若物理饰品/发束骨骼过多，必须保留全部 21 根核心人形骨与 30 根手指骨，并把超出 `240` 根的最末端叶子物理骨向父骨折叠合并。
4. **第一人称手部防裁剪与防撕裂原则**：
   - 第一人称 `hand` 预制体的 `SkinnedMeshRenderer` **必须设置 `updateWhenOffscreen = true`** 并扩大 `localBounds`，防止玩家在特定转头、斜握、举枪瞄准角度下触发视锥剔除导致手部消失。
   - 若模型自带短手套（后缘止于手背或掌心），**禁止直接拉伸原有掌根/拇指顶点去够手腕**（会导致拇指根严重撕裂）。必须保持原手套三角面不动，仅从开口边界环挤出 2 圈平滑袖口并分配 `Palm + Forearm3` 过渡权重。

---

## 二、路径约定与环境检查

AI 执行任何步骤前先定位以下逻辑路径（**禁止写入个人绝对路径**）：
- `<PKG_ROOT>`：本 `SKILL.md` 所在版本目录（包含 `01-ModReady/` 和 `02-Tools/`）
- `<PMX_PATH>`：目标角色 `.pmx` 文件路径（需确认同级或 `Textures/` 下贴图完整）
- `<WORK_DIR>`：本次移植工作目录（如 `./work/<char_id>/`）
- `<UNITY_PROJECT>`：**Unity `2022.3.43f1`** 打包工程目录
- `<UNITY_EXE>`：Unity `2022.3.43f1` 可执行文件
- `<GAME_DIR>`：（可选）`0.16.9.5.40743` 游戏目录（**未获用户许可前不得直接写入**）

前置校验：`python -c "import numpy; print(numpy.__version__)"`，确认 `Unity 2022.3.43f1` 可用且贴图文件齐全。

---

## 三、全自动执行流水线

### Phase 1：PMX 资产体检与规则化预处理
1. **探测材质槽、贴图与关键骨骼坐标**：
   ```powershell
   python -c "import sys; from pathlib import Path; sys.path.insert(0, r'<PKG_ROOT>/02-Tools'); import extract_dual_rig as e; v, m, b = e.parse_pmx(Path(r'<PMX_PATH>')); print('bones:', len(b), 'neck_y:', [x['pos'][1] for x in b if x['jp']=='首']); [print(i, x[0], '|', x[1], '| tris:', len(x[2])//3) for i, x in enumerate(m)]"
   ```
2. **裁剪与补面检查（必要时生成 `<WORK_DIR>/<char>_Trimmed.pmx`）**：
   - **必须过滤的干扰网格**：无贴图或混合叠加用的眼影/发影层（如 `EyeShadow`、`目影`、`发影`）、面部表情贴片（`Emotions`、`表情`）、多余眼球高亮叠加层（`Eyes+`）。这些网格在 `Blend Off` 下会变成糊在脸上的实心灰暗块或悬浮白片。
   - **图集混装模型拆分**：若服装材质按贴图图集命名（如 `Cloth1` / `Cloth2` 横跨头饰、上衣、袖套、裙摆/靴子），应按主导权重骨骼与高度将其拆分为 `Cloth*_Head`（主权重在 `頭` 及其子骨且 `y` 高于领口）、`Cloth*_Arm`（`|x|` 处于大臂外侧，供上装与第一人称手臂共用）、`Cloth*_Upper`、`Cloth*_Lower`。
   - **遮挡挖洞检查**：若原模在紧身衣、裙摆或外套下方原本删除了躯干皮肤面片，裁剪外衣后下摆或开叉处会露空透底。需按周围皮肤曲率在遮挡区背面补齐一块平滑内缩（约 2–3mm）的过渡皮肤，避免穿模或 Z-fighting。
3. **编写 `<WORK_DIR>/part_map.json`**：
   ```json
   {
     "head": ["Face", "UpperTeeth", "LowerTeeth", "Tongue", "Brows", "Lashes", "EyeWhite", "EyesL", "EyesR", "HairA", "HairB"],
     "upper": ["Cth1-Top", "Cth1-Glove", "Cth1-JacketBase", "Cth1-JacketSleeve"],
     "lower": ["Feet(Shoes)", "ToeNails", "Cth5-Socks", "Cth2-Panties", "Cth2-Shoes", "Cth2-OutSkirt"],
     "body_split": ["BodySkin", "BodySkin(Hide)"]
   }
   ```
   根据角色实际顶点 Y 分布调整 `--neck-cut`（略高于 `首` 骨骼、低于下颌/面部最低 Y）与 `--waist-cut`（贴近 `下半身` 骨骼）。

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
> `--scale 0` 会自动按 `1.4696 / bones["首"].y` 校准基础体型；`extract_dual_rig.py` 会自动重连 `足先EX`、重定向 `D` 腿骨权重、过滤 `EyeShadow`/`目影`/`发影`/`表情` 并在超过 `240` 骨时折叠末端物理叶骨。

校验 `<WORK_DIR>/dual_rig_input/` 生成 `Head.json`、`Upper.json`、`Lower.json`、`Skeleton.json`。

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
- 若模型无手套或不需要手腕袖口挤出，传 `--glove-keyword ""`。
- 若模型为按图集拆分后的服装（肩部切分线可能触发 `Upper` 边长校验），可追加 `--skip-arm-repair-check`（Dual-Rig 只需产物 `Body/Hands.json`）。
- 校验 `<WORK_DIR>/fps_hands_work/eft_rebind_input/Body/Hands.json` 生成且无报错。

### Phase 4：Unity `2022.3.43f1` 配置与打包
1. **工程准备**：
   - 将 `<PKG_ROOT>/02-Tools/shaders/*` 放入 `<UNITY_PROJECT>/Assets/`（`GFL2Face6000.shader` 已内置对 `_Surface == 1` 头发的 `ShadowCaster` `clip(-1)`，防止刘海往脸上投射黑影，同时保留完整头发模型）。
   - 将 `<PKG_ROOT>/02-Tools/unity_scripts/DualRig40743Build.cs` 与 `Gfl2CharacterMixBuild.cs` 放入 `<UNITY_PROJECT>/Assets/Editor/`。
   - 将角色贴图放入 `<UNITY_PROJECT>/Assets/<CharId>/Tex/`。
2. **编写 `<WORK_DIR>/dual_rig_spec.json`**：
   基于 `dual_rig_spec.template.json` 为每个材质槽配置 `surface`（`0` 皮肤、`1` 头发、`2` 眼白、`3` 虹膜、`4` 眉睫/`cutoff: 0.25`、`5` 布料金属/含透明通道设 `cutoff: 0.35`、`6` 丝袜）。
   - **发色保护（关键）**：**`_HairColorize` 仅适用于特定银粉挑染调色角色；所有黑发、棕发、红发、金发等常规角色在 `Hair*` 规则中必须设 `"hairColorize": 0.0`**，以保持原生发色。
   - **法线与布料双面**：薄片衣服、裙摆、饰品带、发片设 `"twoSided": true`，防止背面剔除造成“看过去像破面透底”。
3. **运行 Unity 打包第三人称 + 第一人称手臂**：
   - 用 `DualRig40743Build.Build`（`$env:DUAL_RIG_SPEC`）打第三人称 `head / upper / lower`。
   - 用 `Gfl2CharacterMixBuild.BuildAll`（`$env:GFL2_SPEC_PATHS`）打第一人称 `hand`（或确认 `smr.updateWhenOffscreen = true` 已启用）。
   - 检查打包日志确认均通过 `ShadowCaster` Pass 校验与 `BakeMesh` 验证。

### Phase 5：配置挂载、存档解锁与交付
1. 分配唯一 24 位十六进制 ID，生成 `AS_Heads.append.json`、`AS_Clothes.append.json`、`bundles.append.json`。
2. **避免 `DEFAULT_VALUE` 与未解锁问题**：告知用户（或征得同意部署时自动写入）在玩家存档 `customisationUnlocks` 中添加上下装 `suiteId`（`{"id": "<suiteId>", "source": "unlockedInGame", "type": "suite"}`），否则总览界面的上下装栏会显示 `DEFAULT_VALUE`。
3. 在 `KuroDualRig.Profiles.json` 添加对应的 `<char_rig_id>` 预设（与 `rigTag` 去掉 `rig_` 前缀一致），告知用户进游戏后按 **`F11`** 微调。

---

## 四、通用排障检查清单

| 症状 | 常见原因 | 对应排查与解法 |
|---|---|---|
| 特定视角第一人称手臂/枪旁手部消失 | `SkinnedMeshRenderer` 触发视锥裁剪 | 打包脚本确认 `hand` 设置 `smr.updateWhenOffscreen = true` 与足够大的 `localBounds` |
| 身体或手指出现长条拉伸/尖刺 | `D` 腿骨/末端骨未映射、`bindposes` 不一致或硬拉短手套顶点 | 核对 `足D/足先EX` 重映射、`BoneWeight` 归一化，短手套改用边界环挤出 |
| 人物半透明、透过衣服看到背后的枪 | 着色器缺少 `Deferred` Pass 或 `ZWrite Off` / 进了 `Transparent` 队列 | 使用带 `LightMode = Deferred` + `Blend Off` + `ZWrite On` 的 `GFL2Face6000` / `GFL2CharacterMix` |
| 脸部眼周发暗、像挂了黑影/黑眼圈 | 刘海 `ShadowCaster` 投影、未跳过 `EyeShadow`/`目影` 叠加面片 | 确认使用新版 `GFL2Face6000.shader`（头发已 `clip(-1)`）并跳过 `EyeShadow`/`目影`/`发影` |
| 裁剪外衣后腰腹/下摆出现锯齿缺口透底 | 原模型被遮挡皮肤本身挖空 | 补齐内缩 2–3mm 的平滑躯干补面，薄片布料开启 `twoSided: true` |
| 总览界面上下装槽显示 `DEFAULT_VALUE` | 装备了但 `suiteId` 不在存档 `customisationUnlocks` | 补充 `{"id": "<suiteId>", "source": "unlockedInGame", "type": "suite"}` |
