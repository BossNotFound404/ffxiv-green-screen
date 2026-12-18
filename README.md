# Green Screen / 绿幕

Green Screen 是 FF14 的摄影棚插件。在旅馆输入 `/rtstudio`，点「进入摄影棚」，就能用普通视角在黑、白、中灰、红、绿、蓝六种底色间切换。已有五色布景也可以继续用。**v0.9.1** 适用于 Windows x64 和卫月 API 15。进棚后可用 OBS 录整段角色动作和特效，也可用绿幕的单帧拍摄功能。

[下载 Windows 程序包](https://github.com/BossNotFound404/ffxiv-green-screen/releases/download/v0.9.1/GreenScreen-v0.9.1-win-x64.zip) · [同版本源码 ZIP](https://github.com/BossNotFound404/ffxiv-green-screen/archive/refs/tags/v0.9.1.zip) · [版本说明](https://github.com/BossNotFound404/ffxiv-green-screen/releases/tag/v0.9.1)

从 v0.9.0 预览版升级时，先退棚并停用旧插件，再将卫月的开发插件位置改为新 DLL。已生成的棚包可以继续使用。旧面板里的蓝扇序列录制已迁入独立的「特效采集」。两个插件可以分别安装。一起启用时，绿幕面板会显示「打开特效采集」按钮。[特效采集下载与用法](https://github.com/BossNotFound404/ffxiv-vfx-recorder)

## 这个项目是做什么的

**一句话：**在 FF14 里一键进入纯色摄影棚，方便录制攻略视频要用的技能和机制特效。

它利用 Hyperborea 加载一块本地场地，用 Penumbra 换上本机生成的纯色布景，再把场景里会干扰取色的东西都处理掉：环境音、彩色灯光、偏绿的环境光。退棚时，这些临时改动全部还原。要把特效单独导出成素材，请配合同作者的[特效录制器](https://github.com/BossNotFound404/ffxiv-vfx-recorder)。

## 现在做到哪一步

| 版本 | 在哪里 | 状态 |
|---|---|---|
| **v0.9.2** | `main` 分支 · [Releases](https://github.com/BossNotFound404/ffxiv-green-screen/releases) | 稳定版，已发布 |
| **0.10.0-dev** | [`dev/0.10` 分支](https://github.com/BossNotFound404/ffxiv-green-screen/tree/dev/0.10) | 开发中，作者在国服实测过 |

**0.10.0-dev 已完成，并在游戏里测过：**
- **焦距**：一键放大 2 倍或 4 倍，可以选择同时拉远镜头，保持特效大小不变。还有“垂直俯视”。
- **安静的棚**：进棚自动静音游戏环境音，中灰棚的背景声也去掉了，退棚后恢复。
- **不再偏绿**：场景灯改成白光，原副本偏绿的环境光和反射换成中性灰（需要 v0.22 及以上的棚包）。
- **退棚更可靠**：每项设置单独还原，某一项失败不会影响其他项，也不会把人困在棚里。
- **与录制器配合**：录制进行中，绿幕不会移动镜头或切换场景。
- 旧的“拍角色技能”“拍地面预览”默认隐藏（已由录制器取代）；播放特效和打开 VFXEditor 也移到了录制器。

**接下来要做：**
- 整理面板，按钮重新分组；
- 减少对 Hyperborea、Cammy 具体版本的依赖：它们一更新，一键进棚可能失效；
- 更新安装文档，然后正式发布 0.10.0。

下面的安装和使用说明以稳定版为准，开发版的用法基本相同。

## 我需要装哪些插件？

| 要做什么 | 需要加载 | 在绿幕里怎么用 |
|---|---|---|
| 进退棚、换底色、换目标模型 | **Penumbra 1.7.2.1** 和 **Hyperborea 1.0.1.2 或 1.0.1.3** | Penumbra 管理布景并刷新模型。Hyperborea 加载本地场地。进棚后可直接拉远镜头、近垂直俯拍、调整站位、淡出角色、隐藏本人名牌。 |
| 用自由镜头取景 | 基础组合，加 **Cammy 2.1.1.2** | 在「拍摄设置」点「开启 Freecam」。 |
| （旧功能，默认隐藏）暂停并拍摄一件地面预览 | 基础组合，加 **VFXEditor 1.9.4.6 正式版** 和 **Brio 0.8.0.12** | 用 VFXEditor 放置 On Ground 预览，在绿幕里点「拍地面预览」。 |

以上是已适配的版本。部分对接会核对插件的具体构建，升级后请先看面板提示。安装来源、文件校验及各项目的代码用在哪，都有逐项说明。[前置插件安装地址](docs/studio-plugin.md#前置插件从哪里安装) · [实现来源与许可证](docs/dependencies.md)

## 第一次进棚

1. **准备插件。** 在卫月安装并启用上表两项基础插件。首次打开 Penumbra 时设置模组目录，启用模组并保留可用的默认集合。取得本版程序包后解压到固定目录。只有源码时，先按构建指南生成插件 DLL。[从源码编译](docs/build.md)
2. **准备摄影棚布景。** 已在 Penumbra 安装对应稳定棚的朋友可直接复用。首次使用，从自己的客户端生成棚包，把 `RoundTable_StableStage_v0.22.pmp` 放在 `RoundTableStudio.dll` 旁，即可使用六种棚色。只有 v0.16 旧棚时会显示原五色。[本机生成命令](docs/build.md#从自己的客户端生成布景)
3. **让卫月加载绿幕。** 输入 `/xlsettings` →「实验性」→「开发插件位置」，添加 `RoundTableStudio.dll` 并保存。输入 `/xlplugins`，启用 **Green Screen / 绿幕**。
4. **试拍一次。** 在旅馆房间的普通视角输入 `/rtstudio`，点「进入摄影棚」。插件会导入布景，并按需开启 Hyperborea 面板内的 Enable。点两种棚色试拍，再点「退棚」。确认回到原旅馆，原先关闭的 Enable 会随之恢复。[棚内操作与常见问题](docs/studio-plugin.md)

## 当前可以拍出什么？

| 拍摄方式 | 得到的素材 |
|---|---|
| 在纯色棚录制整段动作 | 用平时的录屏工具录制纯色底影片，用于后期抠色。 |
| 用配套的特效录制器（VFX Recorder） | 从游戏绘制阶段提取的「相乘」「相加」两层素材，以及单帧透明 PNG。点「打开特效采集」使用，已替代下面两种旧方法。 |
| （旧功能，默认隐藏）点「拍角色技能」后实际施放一次 | 一张黑棚原帧 `black.png` 和可用「添加」混合叠加的发光层 `glow-add.png`。 |
| （旧功能，默认隐藏）点「拍地面预览」 | 从黑白底估算单帧透明度，用绿棚实拍和黑白复拍检查。通过时生成 `effect.png`；有误差时保留候选图和报告。 |

换模支持八个常用 Boss 预设，也支持输入本机游戏的 ModelChara 行号。更换目标后仍可还原上一次替换的角色。不同骨架的动作表现和还原效果欢迎实测反馈。[换模与拍摄操作](docs/studio-plugin.md#平时怎么拍) · [透明图和发光层的用法](docs/alpha-export.md)

## 许可证

本项目自有代码按 **GNU Affero General Public License 第 3 版或任何更新版本（AGPL-3.0-or-later）** 授权。第三方代码与数据保留各自的版权和许可。游戏素材的权利归原权利人所有。[许可证全文](LICENSE) · [第三方声明](plugin/THIRD-PARTY-NOTICES.txt)
