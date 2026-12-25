# 轻截 · QingJieShot

无水印、低占用的 Windows 截图工具。框选后点 **翻译**，直接在原图上看译文。支持离线中英互译、提取文字、标注、置顶贴图和滚动长截图。

[下载 Windows x64 版](https://github.com/cheseball2030/QingJieShot/releases/latest) · [使用说明](#常用操作) · [翻译与隐私](#翻译与隐私) · [编译与测试](#从源码编译)

![框选后直接翻译或提取文字](docs/capture.png)

## 下载与启动

1. 在 [Releases](https://github.com/cheseball2030/QingJieShot/releases/latest) 下载一个压缩包，解压到固定目录。
2. 电脑需要 [.NET 8 桌面运行时 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0)。双击 `CommandAShot.exe`，在任务栏右下角找到托盘图标。程序未经数字签名，可对照发布页的 SHA-256 校验文件。
3. 首次使用按 **Ctrl+Shift+A** 截图。升级会沿用原来的热键。右键托盘打开设置，可改为 Alt+A 等组合。

| Windows x64 版本 | 0.4.0 主程序大小 | 如何识别文字 |
| --- | ---: | --- |
| 增强版 · 推荐 | 7.00 MB | 内置压缩版 PP-OCRv6，适合中文小字、数字、网址和混排 |
| Lite 精简版 | 0.52 MB | 使用 Windows 已安装的 OCR 语言包，适合主要用于截图和标注的场景 |

增强版需要系统自带的 ONNX Runtime 支持 API 17。引擎无法加载或识别结果为空时会尝试 Windows OCR，手动指定识别语言也会使用 Windows OCR。两版均保留截图翻译。

体积按单个 EXE 的字节数计算，不包含共用运行时及已有的语言包。普通截图按需创建识字面板，增强识字模型闲置约 90 秒后释放。离线翻译在独立进程中执行，完成后退出。为兼容已有设置、密钥和启动项，程序沿用 Command A Shot 的文件名和设置目录。

## 常用操作

下表中的单键只在截图或贴图窗口中生效。

| 要做的事 | 操作 |
| --- | --- |
| 选取画面 | 单击选窗口，拖动框选，Ctrl+A 选当前整屏，框选前按 C 取色 |
| 快速翻译 | 框选后点 **翻译** 或按 **F**。也可以先按 F 再框选，或从托盘选“截图翻译” |
| 对照原文 | 翻译完成后按 F 在原文和译文间切换，复用本次结果。快速翻译时 Enter 复制并退出 |
| 提取文字 | 按 T 或 F4，可在框选前或框选后使用。拖选整行，双击一行或 Ctrl+E 编辑副本，Ctrl+C 复制，Ctrl+Shift+C 合并换行复制 |
| 再截同一块 | 新一次截图时框选前按 R 恢复上次选区。先按 F 再按 R 可重新翻译当前位置。只记当前进程中最后使用的选区坐标 |
| 调整、复制、保存 | 方向键移动，Shift+方向键移动 10 像素。双击选区或 Enter 复制图片，Ctrl+S 保存 PNG |
| 标注 | W 文字，P 画笔，R 矩形，O 椭圆，A 箭头，M 马赛克，B 实色遮盖，V 移动。Ctrl+Z 撤销，Ctrl+Y 重做 |
| 贴图 | 框选后 F3、Ctrl+T 或点击选区内的鼠标中键。滚轮缩放，按 1 复位，Shift+双击切换缩略图，双击或 Esc 关闭 |
| 长截图 | 标注前按 L 或 Ctrl+L，浮窗就绪后慢慢向下滚动，每次不超过半屏。上限为 1600 万像素、30000 像素高或 600 段，先到为准 |

## 翻译与隐私

![英文截图经过本地识别并显示中文译文](docs/translation.png)

右键托盘 → 设置 → 翻译服务。智能互译会将中文为主的内容译成英语，其余译成中文，也可固定目标语言。语言判断采用启发式规则，短句和混排可能判断不准。翻译按原始识别行处理，修改待复制副本不会修改翻译输入。

| 服务 | 费用与限制 | 数据去向 |
| --- | --- | --- |
| 本机 Chrome 中英组件 | 免费、免密钥，仅支持兼容的本机语言包 | 本地完成，不启动浏览器，不发送识别结果 |
| [MyMemory](https://mymemory.translated.net/doc/usagelimits.php) | 免密钥，匿名额度为每日 5,000 字符。适合公开短文 | 文字通过 HTTPS 查询发给 MyMemory 及其翻译合作方，查询可能被记录。请避开敏感信息 |
| [OpenRouter 免费模型](https://openrouter.ai/openrouter/free) | 需有效密钥，受免费模型可用性与[额度](https://openrouter.ai/docs/api/reference/limits)限制 | OpenRouter 和选中的免费模型提供方 |
| [DeepSeek](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/) | 需有效密钥，按用量收费 | DeepSeek |

首次自动选择会优先检测本机 Chrome 组件，未检测到时提供 MyMemory 选项。首次使用每个在线翻译服务前需分别授权。**翻译只传文字，失败不会自动转用付费服务。** 选择离线服务后，翻译失败也不会上传内容。

离线翻译仅适配 Windows x64 上已核验的 Chrome TranslateKit 2025.11.24.0 与 en_zh 2024.10.8.1。应用校验库和模型的版本及哈希，不下载、不随包分发 Chrome 文件。Chrome 更新、组件缺失或哈希不符时，离线翻译可能不可用。其他语种可手动改选在线服务。

截图与识字默认在本地完成。另行开启 OpenRouter 云端 OCR 且主动选择“云端重试”时，才上传带标注的选区图片。手动云端 OCR 可能收费，与免费翻译是独立的功能。建议先用实色遮盖敏感信息。密钥保存在 Windows 凭据管理器，OpenRouter 翻译与云端 OCR 共用其密钥。程序设置位于 `%LOCALAPPDATA%\CommandAShot`。

### 托盘菜单

跟随系统浅色或深色外观。只有存在贴图或正在滚动截图时，才显示对应操作。

<img src="docs/tray-light.png" alt="浅色托盘菜单" width="300"> <img src="docs/tray-dark.png" alt="深色托盘菜单含动态操作" width="300">

以上画面均由测试程序使用模拟内容绘制。

## 从源码编译

Windows x64，.NET 8 SDK。首次还原需访问 NuGet 或使用已有的包缓存。项目已带压缩模型，常规构建无需安装 Python 或 Node.js。

```powershell
dotnet publish .\src\CommandAShot.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o .\release
dotnet publish .\src\CommandAShot.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -p:Lite=true -o .\release\Lite
```

- [Windows 界面与本地识别](src/CommandAShot.Windows) · [核心逻辑与翻译客户端](src/CommandAShot.Core-source/CommandAShot.Core)
- [离线测试](tests/README.md) · [第三方说明与模型变更](licenses/MODEL-CHANGES.md) · [第三方许可](licenses/)

感谢 [SnipLite](https://github.com/MrTangLuyao/sniplite) 提供的轻量化与快捷操作思路。
