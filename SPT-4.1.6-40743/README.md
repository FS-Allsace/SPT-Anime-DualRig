# EFT (SPT 4.1.6 / 40743) 二次元角色双骨架移植套件

> 返回仓库首页：[../README.md](../README.md) | 对应 AI 自动执行指南：[SKILL.md](./SKILL.md)
>
> **原作者发布页**：https://sns.oddba.cn/users/1BggjYlt449 （与 Gemini 协作开发，开源非商用）

---

## 一、本目录包含内容

- **`01-ModReady/`**（开箱即用成品，示范角色仅含**卡萝完整版**）：
  - `BepInEx/plugins/KuroDualRig/KuroDualRig.dll`：核心双骨架重定向插件 + `F11` 校准面板（SPT 4.1.6 / `0.16.9.5.40743` / BepInEx 5 Mono）。
  - `BepInEx/config/KuroDualRig.Profiles.json`：卡萝完整版参考校准参数（进游戏可按 `F11` 随时微调覆写）。
  - `Rgirl-AS/bundles/`：在 Unity `2022.3.43f1` 重打并通过校验的卡萝完整版 `head / upper / lower` + 第一人称 `fps_exact` 手臂包（已包含头发防面部投影 Shader 与第一人称防视角剔除修复）。
  - `Rgirl-AS/config_snippets/`：可直接合并至 `Rgirl-AS` 的 `AS_Heads.append.json`、`AS_Clothes.append.json`、`bundles.append.json`。
- **`02-Tools/`**（全套相对路径自动化移植工具链）：
  - `extract_dual_rig.py`：`.pmx` 提取工具（支持 `--scale 0` 自动按颈部基准缩放、超 `240` 骨自动折叠物理叶骨、自动过滤透明叠加遮罩）。
  - `fps_hands/`：`build_fps_hands.py`（支持 `--part-map`、`--skip-arm-repair-check`，短手套从边界环挤出 2 圈平滑手腕袖口）、`rebind_gfl2_to_eft.py`、`pmx_reader.py`、`eft_ref_template.json`。
  - `unity_scripts/`：`DualRig40743Build.cs`（跳过 `Eyes+` 与 `EyeShadow`）、`Gfl2CharacterMixBuild.cs`（含第一人称 `hand.updateWhenOffscreen = true` 与 `localBounds` 修复）。
  - `shaders/`：`GFL2Face6000.shader`（含 `Deferred` Pass、`ZWrite On` 防透视、头发 `ShadowCaster` 防面部黑影）、`GFL2CharacterMix.shader`、`Gfl2SoftShadow.cginc`。
  - `plugin_src/`：BepInEx 5 Mono 插件 C# 源码与 `Build40743.ps1`。

---

## 二、快速安装卡萝完整版示范包

1. 确保服务端已安装适用于 SPT 4.1.6 (`0.16.9.5.40743`) 的 `Rgirl-AS`。
2. 复制 `01-ModReady/BepInEx/plugins/KuroDualRig/KuroDualRig.dll` 到 `<游戏根目录>/BepInEx/plugins/KuroDualRig/`。
3. *(可选)* 复制 `01-ModReady/BepInEx/config/KuroDualRig.Profiles.json` 到 `<游戏根目录>/BepInEx/config/`。
4. 复制 `01-ModReady/Rgirl-AS/bundles/` 下所有 `.bundle` 到 `Rgirl-AS/bundles/`，并将 `01-ModReady/Rgirl-AS/config_snippets/` 内容合并至对应的 `AS_Heads.json`、`AS_Clothes.json`、`bundles.json`（若存档未自动解锁对应 `suiteId`，需在存档 `customisationUnlocks` 中添加对应解锁项，否则总览下拉框会显示 `DEFAULT_VALUE`）。
5. 启动游戏，在总览或服装商界面切换 **「卡萝-完整版(双骨骼原比例)」**，在藏身处按 **`F11`** 微调身形与握枪位置。

---

## 三、移植其他 `.pmx` 角色

准备 Python 3.10+（`pip install numpy`）与 **Unity `2022.3.43f1`**，直接把 [`SKILL.md`](./SKILL.md) 交给你的 AI Agent 执行即可。
