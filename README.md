# EFT (SPT 4.1.6 / 40743) 二次元角色双骨架移植套件 | Anime Dual-Rig Retargeting Toolkit

> **中文为主** | [English Version](#english-version)
>
> **开发者与 AI 声明**：本工具链由**作者（https://sns.oddba.cn/users/1BggjYlt449 ）与 Gemini 协作开发**，包含 AI 辅助编写与生成的内容，开源免费分享、严禁商用。

> **面向零基础玩家的「许愿式开发」方案**：你不需要懂 3D 建模、骨骼蒙皮、Unity Shader 或 C# 编程。你只需要准备好 **AI Agent（如 Antigravity / Claude / Codex / Cursor 等）**、从**模之屋**下载喜欢的 `.pmx` 模型，并安装好 **Unity 2022.3.43f1** 等基础工具，剩下的提取、重绑、Shader 配置与打包都可以直接把本包里的 [`SKILL.md`](./SKILL.md) 交给 AI 自动完成；进游戏后只需按 `F11` 用可视化面板微调即可。
>
> **为什么选择双骨架重定向？** 由于逃离塔科夫（EFT）原版男性/战术骨骼与二次元人物模型的骨骼比例（头身比、肩宽、腰臀比、四肢长度）存在极大差异，直接套用单骨架强行拉伸很容易破坏角色原本的体态。本方案为了**最大程度保留二次元人物本体的比例美感**而采用「双骨架实时重定向」，同时第一人称单独使用对齐塔科夫骨架的手臂（`fps_exact`）保证端枪手感，并额外提供了 **`F11` 游戏内实时微调工具**，方便玩家按个人喜好微调身高、肩宽、肩高与握枪姿态。

---

## 一、本发布包包含什么（以及不包含什么）

本发布包专注当前最成熟、效果最好的 **「第三人称双骨架原比例重定向 + 第一人称 `fps_exact` 手臂对齐 + 游戏内 `F11` 实时校准」** 方案：

- **开箱即用成品 (`01-ModReady/`)**：
  - `BepInEx/plugins/KuroDualRig/KuroDualRig.dll`：双骨架实时重定向核心插件 + `F11` 游戏内校准面板（适配 SPT 4.1.6 / 客户端版本 `0.16.9.5.40743` / BepInEx 5 Mono）。
  - `BepInEx/config/KuroDualRig.Profiles.json`：**粗略手动对齐参考配置**（包含 `kuro_full_dual` 的身高、肩宽、肩高及部分长枪握持参考参数；不同枪械与站姿仍建议进游戏按 `F11` 微调）。
  - **试验性质的卡萝 (Kuro) 完整角色资源包**（用于验证并跑通双骨架全流程；模型来源：**模之屋《少女前线2：追放》官方开源模型** `GirlsFrontline KuroSSR0101.pmx`）：
    - `heads/kuro_full_dual_40743_head.bundle`、`kuro_full_dual_40743_upper.bundle`、`kuro_full_dual_40743_lower.bundle`（完整保留外套、多层裙摆、发箍、耳环等全部原版服饰装饰）
    - **第一人称专属手臂**：`kuro_dress_fps_exact_hand.bundle`（采用 `fps_exact` 对齐塔科夫第一人称骨架，修正手套袖口并确保端枪不穿模、不悬空）。
  - `Rgirl-AS/config_snippets/`：移植模型进入游戏的接口参考了 **`Rgirl`（`Rgirl-AS`）** 的头部/服装挂载规范，内含可直接合并进 `Rgirl-AS` 的 `AS_Heads.append.json`、`AS_Clothes.append.json`、`bundles.append.json`。
- **全套自动化移植工具与源码 (`02-Tools/`)**：
  - `extract_dual_rig.py`：从任意 `.pmx` 模型提取原比例第三人称 `Head / Upper / Lower / Skeleton` JSON。
  - `fps_hands/`：`build_fps_hands.py`、`rebind_gfl2_to_eft.py`、`pmx_reader.py`、`eft_ref_template.json`，用于全自动生成 `fps_exact` 第一人称手臂。
  - `unity_scripts/`：`DualRig40743Build.cs`（双骨架第三人称打包器）、`Gfl2CharacterMixBuild.cs`（第一人称手臂打包器）。
  - `shaders/`：`GFL2CharacterMix.shader`、`GFL2Face6000.shader`、`Gfl2SoftShadow.cginc`（少前2风格卡通渲染 Shader）。
  - `plugin_src/`：`KuroDualRig` 完整 C# 源码与纯相对路径 `Build40743.ps1`。
- **不包含的内容**：本包只保留当前双骨架重定向与第一人称 `fps_exact` 手臂方案，不包含任何旧版单骨架强制对齐内容。

---

## 二、快速安装试验性质的卡萝模型（已跑通全流程）

### 前置要求
- 游戏版本：逃离塔科夫 `0.16.9.5.40743`（SPT 4.1.6，BepInEx 5）
- 已安装服装扩展前置 Mod：`Rgirl-AS`（本套件进游戏挂载接口参考了 `Rgirl`）

### 安装步骤
1. **安装双骨架插件**：
   将 `01-ModReady/BepInEx/plugins/KuroDualRig/KuroDualRig.dll` 复制到游戏目录的：
   `BepInEx/plugins/KuroDualRig/KuroDualRig.dll`
2. **（可选）放入粗略手动对齐参考配置**：
   将 `01-ModReady/BepInEx/config/KuroDualRig.Profiles.json` 复制到游戏目录的：
   `BepInEx/config/KuroDualRig.Profiles.json`
   > 说明：这是一份针对卡萝身形的粗略手动对齐参考配置，可直接体验大致效果，之后可随时在游戏内按 `F11` 覆盖保存你自己的手感参数。
3. **导入角色资源包与配置**：
   - 将 `01-ModReady/Rgirl-AS/bundles/` 下的所有 `.bundle` 文件（包含 `heads/` 子目录）复制到 `user/mods/Rgirl-AS/bundles/`。
   - 将 `01-ModReady/Rgirl-AS/config_snippets/` 中的 JSON 条目分别合并到 `Rgirl-AS` 对应的 `AS_Heads.json`、`AS_Clothes.json`、`bundles.json` 中（若你的服商需要解锁条目，按 `Rgirl-AS` 常规格式加入解锁列表即可）。
4. **启动游戏体验**：
   在服装商（Ragman）或角色创建界面选择 **「卡萝-完整版(双骨骼原比例)」**，进入藏身处靶场或战局即可。

---

## 三、零基础移植其他模型（许愿式开发全流程）

如果你想把**模之屋**上的其他二次元角色（如少前、碧蓝、鸣潮等 `.pmx` 模型）移植到塔科夫，只需按以下清单准备好环境，然后把 [`SKILL.md`](./SKILL.md) 交给你的 AI Agent。

### 1. 你需要准备的东西
1. **一个 AI Agent**：如 Antigravity、Claude Code、Codex、Cursor 等能够读写本地文件和执行命令的 AI 工具。
2. **原始模型文件**：从 [模之屋 (Aplaybox)](https://www.aplaybox.com/) 下载你喜欢的角色模型压缩包并解压，确认里面有 `.pmx` 文件和贴图文件夹（`.png` / `.tga` / `.bmp`）。
3. **Python 3.10+**：安装时勾选 `Add Python to PATH`，并安装依赖：
   ```powershell
   pip install numpy
   ```
4. **Unity Hub + Unity 2022.3.43f1**：
   必须使用 **2022.3.43f1**（与 EFT 40743 运行时版本完全一致），安装时包含 Windows Build Support (IL2CPP/Mono 均可，默认即可)。
5. **（仅重新编译 C# 插件时需要）**.NET SDK 8/9/10（仅使用现成 `KuroDualRig.dll` 则无需安装）。

### 2. 对 AI 说一句话开始「许愿」
把下载好的模型文件夹和本发布包放在同一个工作目录，对你的 AI Agent 发送类似指令：
> 「请阅读 `KuroDualRig-40743-Release/SKILL.md`，帮我把 `<模型路径>/xxx.pmx` 移植成 SPT 40743 的双骨架角色包，并用 Unity 2022.3.43f1 打出 bundle 后告诉我怎么放进游戏。」

### 3. 整体自动化流程概览（由 AI 按 `SKILL.md` 执行）
1. **分析 PMX 材质与贴图**：读取 `.pmx` 中的材质槽名称，自动归类到 `Head`（脸/眼/发/头饰）、`Upper`（上衣/手套/外套）、`Lower`（裙子/裤袜/鞋）。
2. **提取第三人称双骨架**：调用 `02-Tools/extract_dual_rig.py` 导出 `Head.json`、`Upper.json`、`Lower.json`、`Skeleton.json`（保留角色 100% 原始身材比例与全部服饰）。
3. **生成 `fps_exact` 第一人称手臂**：调用 `02-Tools/fps_hands/build_fps_hands.py` 提取并对齐第一人称手臂与手套（保证端枪瞄准时手指、掌心、手套与塔科夫枪械骨架严丝合缝）。
4. **Unity 2022.3.43f1 打包**：将 `02-Tools/shaders/`、`02-Tools/unity_scripts/`、角色贴图及 `dual_rig_spec.json` 放入 Unity 工程，执行批处理打包出 4 个 `.bundle` 文件。
5. **生成 `Rgirl-AS` 配置**：产出可直接合并的 JSON 片段，交付给你放进游戏。

---

## 四、游戏内 `F11` 实时校准面板使用指南

进入藏身处（推荐直接站在靶场前）或战局后，按 **`F11`** 即可打开/关闭双骨架校准工具：

- **鼠标与视角控制**：打开面板后会自动解锁鼠标并接管视角输入（角色不会再跟着鼠标乱转枪口）；关闭面板后立即恢复正常游戏控制。
- **身形与肩部实时微调（第三人称）**：
  - `RigScale`：整体身高缩放（默认约 `0.98 ~ 1.00`）。
  - `GroundOffsetCm`：脚底接地高度偏移（cm）。
  - `ShoulderWidthCm` / `ShoulderHeightCm` / `ShoulderForwardCm`：实时调节双肩宽度、肩部高度与前后偏移，快速解决穿甲、垫肩或手臂过窄问题。
  - `ClavicleSlopeDeg`：锁骨倾角微调。
- **3D 手部 Gizmo 精调**：
  - 支持在 **`仅平移箭头`** 与 **`仅旋转圆环`** 之间互斥切换，直接拖拽左手（辅手）或右手（主手）对齐枪托与护木。
  - 支持 **`Ctrl+Z` 撤销**，按当前枪械类型（如长枪无前握把/有前握把）分别保存，点击保存后会写入 `BepInEx/config/KuroDualRig.Profiles.json`。
- **预览辅助开关**：
  - `地面参考网格 (Y=0)`：帮助观察脚底是否悬空或陷地。
  - 预览自由相机：支持 `WASD + QE` 移动、鼠标中键平移、右键旋转、滚轮缩放，方便 360° 检查全身贴合度。

---

## 五、开源许可与版权致谢（必读）

- **原作者发布页**：https://sns.oddba.cn/users/1BggjYlt449
- **开源许可协议**：本项目遵循 [LICENSE](./LICENSE)（开源非商用署名许可 / 参考 CC BY-NC-SA 4.0）：
  - **允许**：免费下载、开源学习、自行修改与二次适配其他角色。
  - **严禁商用**：禁止任何形式的售卖、倒卖、付费群/付费定制打包或盈利性分发。
  - **必须保留出处**：任何修改版或衍生作品须保留原作者发布页（`https://sns.oddba.cn/users/1BggjYlt449`）及相同开源非商用许可。
- **版权与致谢**：
  - **模型版权**：内置试验性卡萝模型来自**模之屋《少女前线2：追放》官方开源模型**（`GirlsFrontline KuroSSR0101.pmx`），角色及美术资产版权归属 **《少女前线2：追放》（散爆网络 / Sunborn）** 所有。
  - **接口致谢**：移植模型挂载进游戏的接口规范参考了 **`Rgirl`（`Rgirl-AS`）**，特此向 `Rgirl` 原作者致谢。

---

## English Version

> **AI & Authorship Notice**: This toolkit was **co-developed by the author (https://sns.oddba.cn/users/1BggjYlt449) and Gemini**, and includes AI-assisted code and documentation. Open-source and strictly **non-commercial**.

### Overview
Because Escape from Tarkov (EFT) character skeletons differ drastically in proportions from anime character rigs, stretching an anime mesh onto a single EFT skeleton easily distorts its original aesthetics. This toolkit uses **Dual-Rig Real-Time Retargeting** to preserve the anime character's original proportions and full outfit details in third-person, paired with **`fps_exact` first-person arms** aligned to the EFT first-person rig for clean weapon handling, plus an in-game **`F11` real-time calibration panel**.

### What's Included
- **`01-ModReady/`**:
  - `BepInEx/plugins/KuroDualRig/KuroDualRig.dll`: Core dual-rig retargeting plugin & `F11` in-game calibration UI (for SPT 4.1.6 / `0.16.9.5.40743` / BepInEx 5).
  - `BepInEx/config/KuroDualRig.Profiles.json`: Rough manual alignment reference config (you can overwrite it anytime via `F11` in-game).
  - Experimental full **Kuro** AssetBundles (head, upper, lower + shared `fps_exact` FPS hands) and `Rgirl-AS` config snippets.
- **`02-Tools/`**:
  - Relative-path Python extraction & `fps_exact` hand alignment scripts (`extract_dual_rig.py`, `fps_hands/`), `GFL2` toon shaders, Unity `2022.3.43f1` bundle builders (`DualRig40743Build.cs`, `Gfl2CharacterMixBuild.cs`), and full C# plugin source (`plugin_src/`).
- **`SKILL.md`**: Ready-to-use AI Agent automation guide so beginners can port new `.pmx` characters with Unity `2022.3.43f1` + Python (`numpy`).

### Quick Install (Experimental Kuro Sample)
1. Install `Rgirl-AS` for SPT 4.1.6 (`0.16.9.5.40743`).
2. Copy `01-ModReady/BepInEx/plugins/KuroDualRig/KuroDualRig.dll` to `<GameDir>/BepInEx/plugins/KuroDualRig/`.
3. *(Optional)* Copy `01-ModReady/BepInEx/config/KuroDualRig.Profiles.json` to `<GameDir>/BepInEx/config/`.
4. Copy `01-ModReady/Rgirl-AS/bundles/*` to `Rgirl-AS/bundles/` and merge the entries in `01-ModReady/Rgirl-AS/config_snippets/` into `AS_Heads.json`, `AS_Clothes.json`, and `bundles.json`.
5. Press **`F11`** in the Hideout to fine-tune `RigScale`, `GroundOffsetCm`, `ShoulderWidthCm`, `ShoulderHeightCm`, and 3D hand grip gizmos.

### License & Credits
- **Original Author Release Page**: https://sns.oddba.cn/users/1BggjYlt449
- **License**: Open-Source Non-Commercial Attribution (see [LICENSE](./LICENSE), modeled after CC BY-NC-SA 4.0). Free to use, study, and modify; **strictly non-commercial**; derivatives must retain the original author page.
- **Model Copyright**: Experimental Kuro model is from **Aplaybox (模之屋) Girls' Frontline 2: Exilium official open-source release** (`GirlsFrontline KuroSSR0101.pmx`); character & art assets belong to **Girls' Frontline 2: Exilium (Sunborn)**.
- **Interface Credit**: In-game mounting structure references **`Rgirl` (`Rgirl-AS`)**.
