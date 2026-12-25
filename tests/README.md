# 测试

在 Windows x64 和 .NET 8 SDK 上，从仓库根目录运行。测试使用合成图和模拟服务，不截图、不操作系统剪贴板、不使用真实云端密钥。

```powershell
dotnet run --project tests/ui/UiTests.csproj -c Release -r win-x64
dotnet run --project tests/tray/TrayTests.csproj -c Release
dotnet run --project tests/scroll/ScrollTests.csproj -c Release
dotnet run --project tests/cloud-offline/CloudOfflineTests.csproj -c Release
dotnet run --project tests/compat/CompatibilityTests.csproj -c Release
```

- 界面测试检查不同缩放比例、窄屏布局、识字与翻译按钮、标注、遮盖、撤销、贴图和最近选区。检测到兼容的本地中英组件时还会验证从点击“翻译”到译文回填及切换原文的完整流程。该项需要能识别英文的 OCR 引擎。
- 托盘测试通过隐藏控件验证亮色、暗色、键盘选择、缩放和动态菜单项。
- 长截图测试使用模拟的滚动、固定栏、纹理和重复画面。
- 在线服务的离线测试使用模拟 HTTP 响应，覆盖取消、超时、限流、缺行、鉴权、费用限制和格式校验。
- 兼容性测试使用独立临时目录模拟缺组件、版本不匹配和文件缺失。有本机组件时，在独立进程测试实际双向翻译和文件校验失败。不会修改 Chrome 目录。

## 本地 OCR 对比

```powershell
dotnet build src/CommandAShot.csproj -c Release -r win-x64
dotnet build tests/OcrBench.csproj -c Release
$bench = '.\tests\bin\Release\net8.0-windows\OcrBench.dll'
$app = '.\src\bin\Release\net8.0-windows\win-x64'
dotnet $bench $app
dotnet $bench $app --layout
dotnet $bench $app --extended
dotnet $bench $app --idle
```

使用包含 `轻截.dll` 的常规编译目录。常规组为 15 张有字图和 1 张空白图，版面组为 5 张有字图和 1 张空白图，扩展组含 60 张不同字号和底色的图片。字符错误率按每图 Levenshtein 编辑距离之和除以总原文长度，raw 统计含空白的结果。实际效果随字体、截图内容和运行环境变化。

`--idle` 会等待约 94 秒，确认增强版识字引擎释放并能重新加载。`--image=文件路径` 可识别一张本机图片，结果只输出到当前终端。手动验收时还应检查系统快捷键、输入法、真实多屏以及在不同应用中粘贴。
