# PlayHome 导出工作台 0.4

整合最新版材质处理、静态导出、骨骼导出与探针安装的 Windows 工作台。独立保留旧版本。

## 便携版使用

完整解压便携包，运行 PlayHomeExportWorkbench.exe。不要单独移动 EXE，保留 _internal 目录。便携版已包含 Python、Tk 和 Pillow，无需安装这些环境。建议放在可写目录。

1. 选择游戏根目录。需要 PlayHome64bit_Data/Managed 和已安装的 IPA/IllusionPlugin 插件加载环境。
2. 选择快照目录和最终输出目录，两者用途不同，快照目录存游戏原始采集数据，输出目录存转换后的 OBJ/GLB。
3. GLB 转换请指定 Blender 4.x 的 blender.exe。程序后台调用，不需要学习 Blender。OBJ 无需 Blender。预览器可指定 Castle 等支持模型文件参数的 EXE。
4. 退出游戏，点击「安装 / 更新探针」。旧探针及配置自动备份到游戏 Plugins/CharacterBridgeBackups，安装失败会恢复。
5. 重新启动游戏，进入单人角色编辑器。F9 采集静态模型，F7 采集骨骼与模型。工作台会监听采集完成记录并转换。F7 输出骨骼请选择 GLB，OBJ 不支持骨骼。
6. 可选白模或带贴图，生成文件含导出时间，重名自动编号。双击结果可用指定查看器预览。「删除导出」将本工作台登记的产物移到同目录回收区。
7. 「处理最近一次采集」仅处理所选快照目录中最近完成的一次采集。首次启动不会自动处理所有旧文件。

## 探针与配置

发行包包含本项目编译的 CharacterBridgeProbe.dll，不包含游戏 DLL。安装仅替换本项目探针并写入 CharacterBridgeProbe.output.txt，不修改游戏资源。探针每次采集读取该配置，无配置时写入游戏根目录 CharacterBridgeOutput。切换快照目录后需退出游戏并重新点击安装，确保游戏与工作台目录一致。不要同时运行多个工作台操作同一探针。

故障日志位于系统临时目录 PlayHome-CharacterBridge-Probe.log。安装后须重启游戏才加载新 DLL。若杀毒软件隔离文件，请先核对发行 SHA256 与检测记录，不建议关闭防护。

回退时退出游戏，从 Plugins/CharacterBridgeBackups 对应日期复制旧 DLL 和配置回 Plugins。首次安装没有旧文件时，可移走本项目 DLL 和配置。

## 骨骼与显示限制

F7 骨骼转换暂仅支持单人物快照。保留头、颈及身体控制，头部细分表情骨骼折叠到头骨，不提供表情重建。依赖游戏已有蒙皮，不重建任意模型骨架。颜色、透明度、法线、粗糙度等以便携材质近似转换，无法保证外部查看器复现游戏专用着色器、灯光和后期效果。

F8/F10 为原探针诊断功能，不作为日常导出步骤。本工具未实现身体与服饰分开输出的独立选项。

## 开发与源码运行

Python 3.10+（含 Tk），依赖见 requirements.txt。双击启动工作台.cmd，可在已安装 Python 的系统建立 .venv 并安装 Pillow。便携 EXE 优先启动，无需联网配置。GLB 转换依赖使用者自行提供的 Blender 4.x，不自动下载大型第三方软件。

编译探针使用 Windows .NET Framework csc，并从使用者游戏目录引用所需程序集，这些程序集不随源码分发。执行 ./build-probe.ps1 -Game <游戏根目录>。

打包需安装 PyInstaller，然后执行 ./build.ps1 -Python <python.exe路径> -Game <游戏根目录>。输出位于 dist/PlayHomeExportWorkbench。GUI 在 workbench.py，安装逻辑在 setup_tools.py，材质处理在 materials02.py，转换脚本 convert_glb.py 和 rig.py 由 Blender 后台执行。

## 发布范围与许可

本整合版源代码采用 GPL-2.0-or-later，见 LICENSE，保留源码中已有版权声明。运行时的 Python、Tcl/Tk、Pillow、PyInstaller 等沿用各自许可与运行时例外条款，便携包附第三方许可。原游戏、Unity、IPA、Blender 和外部查看器归各自权利人所有，未随包分发。

公开包不含本机 settings.json、游戏 DLL、人物模型、纹理、采集快照、预览图和其他个人文件。依赖与上游项目请参考 Python https://www.python.org/ 、Pillow https://python-pillow.github.io/ 、PyInstaller https://pyinstaller.org/ 、Blender https://www.blender.org/ 。探针针对现有 IPA 插件接口开发，并非官方游戏工具。

## 免责说明

在适用法律允许的最大范围内按现状提供，不保证适销性、特定用途适用性、输出准确性或与所有游戏版本和模组兼容。修改探针、转换、删除、覆盖前请备份数据。本工具不能隔离恶意模型或插件。使用者须确认对人物、游戏资源和导出内容具有所需使用及分发权限。程序许可不授予第三方资产的权利。日志、配置和截图可能含个人路径，分享前自行检查。作者和分发者的无担保和责任限制以 GPL 及适用法律为准，不排除不可依法排除的权利和责任。
