# EFT 二次元角色双骨架移植套件 | SPT Anime Dual-Rig Retargeting Toolkit

> **中文为主** | [English Version](#english-version)
>
> **开发者与 AI 声明**：本工具链由**作者（https://sns.oddba.cn/users/1BggjYlt449 ）与 Gemini 协作开发**，包含 AI 辅助编写与生成的代码与文档，开源免费分享、严禁商用。
>
> **面向零基础玩家的「许愿式开发」方案**：你不需要懂 3D 建模、骨骼蒙皮、Unity Shader 或 C# 编程。准备好 **AI Agent**（Antigravity / Claude Code / Codex / Cursor 等）、从**模之屋**下载喜欢的 `.pmx` 模型以及对应版本的 **Unity**，把对应版本目录里的 `SKILL.md` 交给 AI，即可全自动完成提取、重绑、着色器打包与配置；进游戏按 **`F11`** 微调即可。

---

## 一、版本选择（请按你的 SPT 版本进入对应目录）

| SPT / 客户端版本 | 运行环境 | Unity 打包版本 | 插件目录 / 服务端接口 | 目录入口 |
|---|---|---|---|---|
| **SPT 4.1.6 (`0.16.9.5.40743`)** | BepInEx 5 (Mono) | **Unity `2022.3.43f1`** | `Rgirl-AS` | [`SPT-4.1.6-40743/`](./SPT-4.1.6-40743/README.md) · [`SKILL.md`](./SPT-4.1.6-40743/SKILL.md) |
| **SPT 5.0 BE (`1.3.5.1.48982`)** | BepInEx 6 (IL2CPP) | **Unity `6000.5.7f1`** | `RGirl5` | [`SPT-5.0-48982/`](./SPT-5.0-48982/README.md) · [`SKILL.md`](./SPT-5.0-48982/SKILL.md) |

---

## 二、核心技术架构（双版本通用）

1. **第三人称原比例双骨架实时重定向**：保留角色原比例独立骨架，不将角色网格式强行拉伸套进 EFT 男性骨架，避免比例失真、肩宽异常与关节扯裂。
2. **第一人称 `fps_exact` 独立手臂**：第一人称视角使用精准对齐 EFT 第一人称骨骼的手臂/手套网格（含 `updateWhenOffscreen = true` 防视角剔除消失、边界环挤出式手腕袖口平滑包裹），确保端枪、瞄准、换弹手感不穿模不悬空。
3. **游戏内 `F11` 实时校准**：支持实时调节角色缩放（`RigScale`）、接地高度（`GroundOffsetCm`）、肩宽/肩高（`ShoulderWidthCm` / `ShoulderHeightCm`）、IK 权重、手指跟随与分武器族握持位姿三维 Gizmo。
4. **二次元延迟管线着色器（`GFL2Face6000` / `GFL2CharacterMix`）**：完整实现 `Deferred` Pass（`ZWrite On`、`Blend Off`）与软阴影控制，解决延迟渲染管线下的半透明/透视枪械、刘海面部投影及过暗眼窝阴影问题。

---

## 三、开源许可与版权致谢（必读）

- **原作者发布页**：https://sns.oddba.cn/users/1BggjYlt449
- **开源许可协议**：本项目遵循 [LICENSE](./LICENSE)（开源非商用署名许可 / 参考 CC BY-NC-SA 4.0）：
  - **允许**：免费下载、开源学习、自行修改与二次适配其他角色。
  - **严禁商用**：禁止任何形式的售卖、倒卖、付费群/付费定制打包或盈利性分发。
  - **必须保留出处**：任何修改版或衍生作品须保留原作者发布页（`https://sns.oddba.cn/users/1BggjYlt449`）及相同开源非商用许可。
- **版权与致谢**：
  - **示范模型**：两个版本均附带**卡萝完整版**试验性示范包，原模来自**模之屋《少女前线2：追放》官方开源模型**（`GirlsFrontline KuroSSR0101.pmx`），美术资产版权归属 **《少女前线2：追放》（散爆网络 / Sunborn）** 所有。
  - **接口致谢**：挂载进游戏的服务端接口规范参考了 **`Rgirl`（`Rgirl-AS` / `RGirl5`）**，特此致谢。

---

## English Version

> **AI & Authorship Notice**: Co-developed by the author (https://sns.oddba.cn/users/1BggjYlt449) and Gemini. Strictly open-source and **non-commercial**.

### Version Index
- **SPT 4.1.6 (`0.16.9.5.40743`, BepInEx 5 Mono, Unity `2022.3.43f1`)**: See [`SPT-4.1.6-40743/`](./SPT-4.1.6-40743/README.md) and [`SPT-4.1.6-40743/SKILL.md`](./SPT-4.1.6-40743/SKILL.md)
- **SPT 5.0 BE (`1.3.5.1.48982`, BepInEx 6 IL2CPP, Unity `6000.5.7f1`)**: See [`SPT-5.0-48982/`](./SPT-5.0-48982/README.md) and [`SPT-5.0-48982/SKILL.md`](./SPT-5.0-48982/SKILL.md)
