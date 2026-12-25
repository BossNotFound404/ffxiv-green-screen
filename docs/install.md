# Green Screen / 绿幕 0.10.0 安装说明

Windows x64 · 卫月（Dalamud）API 15

## 第一次安装

1. 在卫月安装并启用 **Penumbra** 和 **Hyperborea**。Penumbra 要先设好模组目录、启用模组，并保留可用的默认集合。[安装地址和适配版本](studio-plugin.md#前置插件从哪里安装)
2. 把程序包解压到一个固定的文件夹，`RoundTableStudio.dll`、`RoundTableStudio.json` 和 `RoundTableStudio.deps.json` 要放在一起。
3. 准备布景。布景用你自己的游戏文件生成，不能随程序包公开分发。下载同版本的源码，在源码文件夹里运行下面的命令，路径换成自己的客户端：

   ```powershell
   python build.py --studio --sqpack "D:\Games\FFXIV\game\sqpack"
   ```

   把生成的 `output/studio/RoundTable_StableStage_v0.22.pmp` 放在 DLL 旁边。第一次进棚时会自动导入 Penumbra。
4. 输入 `/xlsettings`，在「实验性 › 开发插件位置」添加 `RoundTableStudio.dll`，再到 `/xlplugins` 启用 **Green Screen / 绿幕**。
5. 进旅馆房间，输入 `/rtstudio`，点「进入摄影棚」。换两种底色试试，再点「退棚」，确认回到原来的房间。

## 从旧版升级

1. 先退棚回到旅馆，在卫月里停用旧的绿幕。
2. 解压到新文件夹，把开发插件位置改成新的 DLL，再启用。原来的设置、记住的站位和已经导入的布景都会保留。
3. 棚包还是 v0.16 到 v0.20 的，建议换成 v0.22：旧棚包没有中性的环境光。v0.16 只有五种底色，没有中灰。
4. 装着 Cammy 的不用卸载，但不再需要它：在「镜头」页点「开启自由镜头」用的是绿幕自带的。想继续用 Cammy 的，在「高级」页勾选「改用 Cammy 的自由镜头」。

## 配合特效录制器

安装[特效录制器](https://github.com/BossNotFound404/ffxiv-vfx-recorder)后，输入 `/vfxrec`，或者点绿幕面板的「打开特效录制」。录制器 0.8.0 要配绿幕 0.10.0：批量录制时调镜头和角色高度，要靠绿幕提供的功能。

本项目自有代码按 AGPL-3.0-or-later 提供，包内附有 `LICENSE` 和 `THIRD-PARTY-NOTICES.txt`。
