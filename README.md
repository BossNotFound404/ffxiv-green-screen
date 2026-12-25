# Green Screen / 绿幕

Green Screen 是 FF14 的摄影棚插件。在旅馆输入 `/rtstudio`，点「进入摄影棚」，就能在黑、白、中灰、红、绿、蓝六种底色之间切换，用来录角色动作和特效。适用于 Windows x64 和卫月 API 15。

它利用 Hyperborea 加载一块本地场地，用 Penumbra 换上本机生成的纯色布景，再把场景里会干扰取色的东西都处理掉：环境音、彩色灯光、偏绿的环境光。退棚时，这些临时改动全部还原。要把特效单独导出成素材，请配合同作者的[特效录制器](https://github.com/BossNotFound404/ffxiv-vfx-recorder)。

## 现在做到哪一步

| 版本 | 在哪里 | 状态 |
|---|---|---|
| **v0.10.0** | `main` 分支 · [Releases](https://github.com/BossNotFound404/ffxiv-green-screen/releases) | 稳定版，作者在国服实测过 |
| v0.9.2 | [v0.9.2](https://github.com/BossNotFound404/ffxiv-green-screen/releases/tag/v0.9.2) | 上一个稳定版 |

0.10.0 主要的变化：

- **自带自由镜头**，不再需要 Cammy。可以锁定镜头让角色走动；「角色居中」让角色脚下正好在画面正中央。
- **焦距**：一键放大 2 倍或 4 倍，可以同时拉远镜头，特效大小不变、透视更小。还有「垂直俯视」。
- **安静、不偏色的棚**：进棚自动静音游戏环境音，场景灯和环境光换成中性白，退棚恢复。
- **Hyperborea 更新后不用等**：没有实测过的版本，会先核对需要的功能是否都在，由你确认后使用。
- **退棚更可靠**：每项设置单独还原，某一项失败不影响其他项，也不会把人困在棚里。
- **和录制器配合**：批量录制时由录制器调镜头和角色高度；录制进行中，绿幕不会移动镜头或切换场景。
- **面板分页**：镜头、角色、灯光、高级。旧的两种拍摄按钮默认隐藏，已由录制器代替。

完整的变化和升级方法见[更新说明](docs/更新说明-0.10.0.md)，安装见[安装说明](docs/install.md)。

## 我需要装哪些插件？

| 要做什么 | 需要加载 | 在绿幕里怎么用 |
|---|---|---|
| 进退棚、换底色、换目标模型 | **Penumbra 1.7.2.1** 和 **Hyperborea 1.0.1.2 或 1.0.1.3** | Penumbra 管理布景并刷新模型。Hyperborea 加载本地场地。进棚后可直接拉远镜头、近垂直俯拍、调整站位、淡出角色、隐藏本人名牌。 |
| 用自由镜头取景 | 基础组合 | 在「镜头」页点「开启自由镜头」。也可以在「高级」页改用 **Cammy 2.1.1.2** 的自由镜头。 |
| （旧功能，默认隐藏）暂停并拍摄一件地面预览 | 基础组合，加 **VFXEditor 1.9.4.6 正式版** 和 **Brio 0.8.0.12** | 用 VFXEditor 放置 On Ground 预览，在绿幕里点「拍地面预览」。 |

以上是已适配的版本。部分对接会核对插件的具体构建，升级后请先看面板提示。安装来源、文件校验及各项目的代码用在哪，都有逐项说明。[前置插件安装地址](docs/studio-plugin.md#前置插件从哪里安装) · [实现来源与许可证](docs/dependencies.md)

## 第一次进棚

1. **准备插件。** 在卫月安装并启用上表两项基础插件。首次打开 Penumbra 时设置模组目录，启用模组并保留可用的默认集合。只有源码时，先按构建指南生成插件 DLL。[从源码编译](docs/build.md)
2. **准备摄影棚布景。** 已在 Penumbra 安装对应稳定棚的朋友可直接复用。首次使用，从 [Releases](https://github.com/BossNotFound404/ffxiv-green-screen/releases) 下载 `GreenScreen-StageSetup-v0.10.0-win-x64.zip`，完整解压后双击 `GreenScreenStageSetup.exe`，几秒就能用自己的游戏文件生成棚包，不用装 Python。在 Penumbra 里导入生成的 `RoundTable_StableStage_v0.22.pmp`，即可使用六种棚色。只有 v0.16 旧棚时会显示原五色。[详细步骤](docs/install.md) · [从源码生成](docs/build.md#从自己的客户端生成布景)
3. **用链接安装绿幕。** 输入 `/xlsettings` →「实验性功能」→「自定义插件仓库」，填入下面的链接，点右边的加号，再保存。然后在 `/xlplugins` 里搜索 `Green Screen` 并安装，以后可以直接在卫月里更新。配套的[特效录制器](https://github.com/BossNotFound404/ffxiv-vfx-recorder)也在这个链接里，但它另有一个采集扩展要手动装。

   ```
   https://raw.githubusercontent.com/BossNotFound404/ffxiv-green-screen/main/repo.json
   ```

   不想用链接的，下载压缩包手动安装。[两种方法的步骤](docs/install.md)
4. **试拍一次。** 在旅馆房间的普通视角输入 `/rtstudio`，点「进入摄影棚」。插件会导入布景，并按需开启 Hyperborea 面板内的 Enable。点两种棚色试拍，再点「退棚」。确认回到原旅馆，原先关闭的 Enable 会随之恢复。[棚内操作与常见问题](docs/studio-plugin.md)

## 当前可以拍出什么？

| 拍摄方式 | 得到的素材 |
|---|---|
| 在纯色棚录制整段动作 | 用平时的录屏工具录制纯色底影片，用于后期抠色。 |
| 用配套的特效录制器（VFX Recorder） | 从游戏绘制阶段提取的「相乘」「相加」两层素材，以及单帧透明 PNG。点「打开特效录制」使用，已替代下面两种旧方法。 |
| （旧功能，默认隐藏）点「拍角色技能」后实际施放一次 | 一张黑棚原帧 `black.png` 和可用「添加」混合叠加的发光层 `glow-add.png`。 |
| （旧功能，默认隐藏）点「拍地面预览」 | 从黑白底估算单帧透明度，用绿棚实拍和黑白复拍检查。通过时生成 `effect.png`；有误差时保留候选图和报告。 |

「角色」页还可以把选中的目标换成八个常用 Boss 之一，或者输入 ModelChara 行号换成别的怪物，退棚时还原。[换模与拍摄操作](docs/studio-plugin.md#平时怎么拍) · [透明图和发光层的用法](docs/alpha-export.md)

## 许可证

本项目自有代码按 **GNU Affero General Public License 第 3 版或任何更新版本（AGPL-3.0-or-later）** 授权。第三方代码与数据保留各自的版权和许可。游戏素材的权利归原权利人所有。[许可证全文](LICENSE) · [第三方声明](plugin/THIRD-PARTY-NOTICES.txt)
