# Green Screen / 绿幕 0.10.0 安装说明

Windows x64 · 卫月（Dalamud）API 15

## 第一次安装

1. 在卫月安装并启用 **Penumbra** 和 **Hyperborea**。Penumbra 要先设好模组目录、启用模组，并保留可用的默认集合。[安装地址和适配版本](studio-plugin.md#前置插件从哪里安装)
2. 准备布景。布景用你自己的游戏文件生成，所以下载的是一个生成程序，不用装 Python：

   1. 从 [Releases](https://github.com/BossNotFound404/ffxiv-green-screen/releases) 下载 `GreenScreen-StageSetup-v0.10.0-win-x64.zip`，**完整解压**，不要在压缩包里直接打开。
   2. 双击 `GreenScreenStageSetup.exe`。它会自己找到游戏；找到两个客户端时输入编号，找不到时把游戏文件夹拖进窗口。它只读取游戏文件，不会改动。
   3. 几秒后，程序旁边会出现 `RoundTable_StableStage_v0.22.pmp`。在 Penumbra 的模组页导入这个文件，不用自己启用，进棚时绿幕会处理。手动安装绿幕的，也可以把它放到 `RoundTableStudio.dll` 旁边，第一次进棚时会自动导入。

   这个文件里有游戏素材，只给自己用，不要公开上传。已经在 Penumbra 里装过 v0.22 布景的，不用再做。会用 Python 的也可以[从源码生成](build.md#从自己的客户端生成布景)。
3. 安装绿幕，下面两种方法选一种。

   **用链接安装**，以后可以直接在卫月里更新：输入 `/xlsettings`，打开「实验性功能」，在「自定义插件仓库」里填入下面的链接，点右边的加号，再保存。然后在 `/xlplugins` 里搜索 `Green Screen` 并安装。

   ```
   https://raw.githubusercontent.com/BossNotFound404/ffxiv-green-screen/main/repo.json
   ```

   **手动安装**：从 [Releases](https://github.com/BossNotFound404/ffxiv-green-screen/releases) 下载 `GreenScreen-v0.10.0-win-x64.zip`，解压到一个固定的文件夹，`RoundTableStudio.dll`、`RoundTableStudio.json` 和 `RoundTableStudio.deps.json` 要放在一起。在 `/xlsettings` 的「实验性功能 › 开发版插件位置」添加 `RoundTableStudio.dll`，再到 `/xlplugins` 启用 **Green Screen / 绿幕**。
4. 进旅馆房间，输入 `/rtstudio`，点「进入摄影棚」。换两种底色试试，再点「退棚」，确认回到原来的房间。

## 从旧版升级

1. 先退棚回到旅馆，在卫月里停用旧的绿幕。
2. 改用链接安装的，先在 `/xlplugins` 里把旧的关掉，再把「开发版插件位置」里绿幕那一行删掉，保存后重开游戏，然后按上面的方法安装，两种方法不要同时用。继续手动安装的，解压到新文件夹，把开发版插件位置改成新的 DLL，再启用。原来的设置、记住的站位和已经导入的布景都会保留。
3. 棚包还是 v0.16 到 v0.20 的，建议换成 v0.22：旧棚包没有中性的环境光。v0.16 只有五种底色，没有中灰。
4. 装着 Cammy 的不用卸载，但不再需要它：在「镜头」页点「开启自由镜头」用的是绿幕自带的。想继续用 Cammy 的，在「高级」页勾选「改用 Cammy 的自由镜头」。

## 配合特效录制器

安装[特效录制器](https://github.com/BossNotFound404/ffxiv-vfx-recorder)后，输入 `/vfxrec`，或者点绿幕面板的「打开特效录制」。录制器 0.8 和 0.9 都要配绿幕 0.10.0：批量录制时调镜头和角色高度，要靠绿幕提供的功能。

本项目自有代码按 AGPL-3.0-or-later 提供，包内附有 `LICENSE` 和 `THIRD-PARTY-NOTICES.txt`。
