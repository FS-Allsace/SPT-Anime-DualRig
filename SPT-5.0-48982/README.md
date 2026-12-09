# EFT (SPT 5.0 BE / 48982) 二次元角色双骨架移植套件

> 返回仓库首页：[../README.md](../README.md) | 对应 AI 自动执行指南：[SKILL.md](./SKILL.md)
>
> **原作者发布页**：https://sns.oddba.cn/users/1BggjYlt449 （与 Gemini 协作开发，开源非商用）

---

## 一、本目录包含内容（适配 SPT 5.0 BE / `1.3.5.1.48982` / Unity `6000.5.7f1` / BepInEx 6 IL2CPP）

- **`01-ModReady/`**（开箱即用成品，示范角色仅含**卡萝完整版 `48982`**）：
  - `BepInEx/plugins/KuroDualRig/KuroDualRig.dll`：BepInEx 6 IL2CPP 版双骨架实时重定向插件 + `F11` 校准面板（已内置对 `Camera_inventory` / `Camera_matchmaker` 等 UI 预览相机自动关闭 `HBAO` 组件，消除总览与服装商界面的深眼窝阴影，不影响局内 `HBAO`）。
  - `BepInEx/config/KuroDualRig.Profiles.json`：卡萝完整版参考校准参数（进游戏按 `F11` 可实时微调）。
  - `RGirl5/bundles/`：在 **Unity `6000.5.7f1`** 重打并通过 `BakeMesh` + `ShadowCaster` 校验的卡萝完整版 4 件套（含头发防面部投影、跳过 `EyeShadow`/`Eyes+`、第一人称 `hand.updateWhenOffscreen = true`）。
  - `RGirl5/config_snippets/`：`AS_Heads.append.json`、`AS_Clothes.append.json`、`bundles.append.json` 以及防 `DEFAULT_VALUE` 的 `profile_unlocks.append.json`。
- **`02-Tools/`**（全套相对路径自动化移植工具链）：
  - `extract_dual_rig.py`：`.pmx` 提取工具（支持 `--scale 0` 自动按颈部基准缩放、超 `240` 骨自动折叠物理叶骨、自动过滤 `EyeShadow`/`目影`/`发影`/`Emotions`/`表情`）。
  - `fps_hands/`：`build_fps_hands.py`（边界环挤出 2 圈平滑手腕袖口 + `Palm`/`Forearm3` 权重过渡，支持 `--part-map` 与 `--skip-arm-repair-check`）、`rebind_gfl2_to_eft.py`、`pmx_reader.py`、`eft_ref_template.json`。
  - `unity_scripts/DualRig48982Build.cs`：**一体打包器**——单次运行同时打包第三人称 `head/upper/lower` 与第一人称 `fps_exact` `hand`（已启用 `hand.updateWhenOffscreen = true`）。
  - `shaders/`：`GFL2Face6000.shader`、`GFL2CharacterMix.shader`、`Gfl2SoftShadow.cginc`（专为 Unity 6 + EFT 延迟管线适配）。
  - `plugin_src/`：BepInEx 6 IL2CPP 插件 C# 源码与 `Build48982.ps1`（含 `Mono.Cecil` 零未解析引用校验）。

---

## 二、快速安装卡萝完整版示范包（48982）

1. 确保服务端已安装适用于 SPT 5.0 BE (`1.3.5.1.48982`) 的 `RGirl5`。
2. 复制 `01-ModReady/BepInEx/plugins/KuroDualRig/KuroDualRig.dll` 到 `<48982根目录>/BepInEx/plugins/KuroDualRig/`。
3. *(可选)* 复制 `01-ModReady/BepInEx/config/KuroDualRig.Profiles.json` 到 `<48982根目录>/BepInEx/config/`。
4. 复制 `01-ModReady/RGirl5/bundles/` 下所有 `.bundle` 到 `RGirl5/bundles/`（保留 `heads/` 子目录），将 `01-ModReady/RGirl5/config_snippets/` 对应内容合并至 `bundles.json`、`db/CustomHeads/AS_Heads.json`、`db/CustomClothing/AS_Clothes.json`。
5. **（关键）存档解锁**：把 `profile_unlocks.append.json` 中的 `suiteId`（`692d7500e1f2a3b4c5d68101` 与 `8105`）加入玩家存档 `SPT_Runtime/user/profiles/<profile_id>.json` 的 `customisationUnlocks` 数组中，或进游戏先在 Ragman 服务栏买下，避免总览下拉框显示 `DEFAULT_VALUE`。
6. 启动游戏，选择 **「卡萝-完整版(双骨骼原比例 48982)」**，在藏身处按 **`F11`** 微调即可。

---

## 三、移植其他 `.pmx` 角色

准备 Python 3.10+（`pip install numpy`）与 **Unity `6000.5.7f1`**，直接把 [`SKILL.md`](./SKILL.md) 交给你的 AI Agent 执行即可。
