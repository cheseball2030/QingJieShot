using System.Collections;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;

Console.OutputEncoding = new UTF8Encoding(false);
if (args.Length is < 1 or > 2)
{
    Console.Error.WriteLine("OcrBench <directory containing 轻截.dll> [language, e.g. zh-Hans | --layout | --extended | --image=path | --idle]");
    return 2;
}
string dir = Path.GetFullPath(args[0]);
bool layout = args.ElementAtOrDefault(1) == "--layout";
bool extended = args.ElementAtOrDefault(1) == "--extended";
bool idle = args.ElementAtOrDefault(1) == "--idle";
string? file = args.ElementAtOrDefault(1)?.StartsWith("--image=") == true ? args[1]["--image=".Length..] : null;
string? language = layout || extended || idle || file != null ? null : args.ElementAtOrDefault(1);
string[] roots = { dir, Path.Combine(dir, "runtimes", "win-x64", "native"), Path.Combine(dir, "runtimes", "win-x64", "lib", "net8.0") };
// Keep native runtime discovery local to the benchmark process.
Environment.SetEnvironmentVariable("PATH", string.Join(Path.PathSeparator, roots.Where(Directory.Exists))
    + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"), EnvironmentVariableTarget.Process);
var context = AssemblyLoadContext.Default;
context.Resolving += (ctx, name) =>
{
    string? path = roots.Select(d => Path.Combine(d, name.Name + ".dll")).FirstOrDefault(File.Exists);
    return path == null ? null : ctx.LoadFromAssemblyPath(path);
};
context.ResolvingUnmanagedDll += (_, name) =>
{
    string? path = roots.Select(d => Path.Combine(d, Path.HasExtension(name) ? name : name + ".dll")).FirstOrDefault(File.Exists);
    return path == null ? IntPtr.Zero : NativeLibrary.Load(path);
};
// Let the OCR service resolve assets relative to the tested build, not this tool.
AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", Path.TrimEndingDirectorySeparator(dir) + Path.DirectorySeparatorChar);
var current = Path.Combine(dir, "轻截.dll");
var dll = context.LoadFromAssemblyPath(File.Exists(current) ? current : Path.Combine(dir, "CommandAShot.dll"));
var service = dll.GetType("CommandAShot.Windows.OcrService", throwOnError: true)!;
var recognize = service.GetMethod("RecognizeAsync", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                                 null, new[] { typeof(Bitmap), typeof(string), typeof(CancellationToken) }, null)
    ?? throw new MissingMethodException(service.FullName, "RecognizeAsync");
Console.WriteLine($"轻截 {dll.GetName().Version}, language={language ?? "auto"}, {RuntimeInformation.FrameworkDescription}");
if (idle)
{
    var engine = dll.GetType("CommandAShot.Windows.LocalOcr", true)!.GetField("_engine", BindingFlags.Static | BindingFlags.NonPublic)!;
    using var sample = Render(new Sample("idle", "测试文字 123", 20));
    async Task<bool> CheckEngine()
    {
        var work = (Task)recognize.Invoke(null,new object?[]{ sample, null, CancellationToken.None })!;
        await work.WaitAsync(TimeSpan.FromSeconds(15));
        Console.WriteLine(Get(Get(work, "Result"), "Text"));
        return engine.GetValue(null) != null && (string)Get(Get(work,"Result"), "LanguageTag") == "PP-OCRv6";
    }
    if (engine.GetValue(null) != null || !await CheckEngine()) return 1;
    Console.WriteLine("First recognition OK, waiting for idle release...");
    await Task.Delay(TimeSpan.FromSeconds(94));
    if (engine.GetValue(null) != null) return 1;
    Console.WriteLine("Idle release OK, checking reload...");
    return await CheckEngine() ? 0 : 1;
}
if (file != null)
{
    using var sample = new Bitmap(file);
    var read = (Task)recognize.Invoke(null,new object?[]{ sample, null, CancellationToken.None })!;
    await read.WaitAsync(TimeSpan.FromSeconds(30));
    var outcome = Get(read,"Result");
    Console.WriteLine(Get(outcome, "LanguageTag"));
    Console.WriteLine(Get(outcome, "Text"));
    return 0;
}
Sample[] samples =
{
    new("日常消息", "明天下午三点开会，请提前十分钟到。", 18),
    new("小字号", "已复制到剪贴板，按快捷键可直接粘贴", 12, ClearType: true),
    new("浅色小字", "仅显示最近七天的消息记录", 13, Fg: 0x989ca4, Bg: 0xf6f8fc),
    new("深色消息", "今晚一起吃饭吗？\n好呀，六点半地铁站见。", 16, 0xe3e3e3, 0x191919, ClearType: true),
    new("深色小字", "剩余时间 02:45  下载速度 8.6 MB/s", 13, 0xc5ced7, 0x1e2531),
    new("绿底气泡", "收到，我到楼下给你打电话。", 17, 0x121212, 0x95ec69),
    new("中英混排", "使用 Windows 11 打开 PDF 文件\n按 Ctrl+C 复制，按 Ctrl+V 粘贴", 15, ClearType: true),
    new("订单编号", "订单号：CN202612160583\n实付金额：128.50 元", 16),
    new("网页链接", "https://example.org/docs?id=1024&lang=zh", 15, 0x1866c5, Font: "Segoe UI"),
    new("邮箱地址", "sample.user+17@example.net", 14, 0x9fbfff, 0x22272e, Font: "Consolas"),
    new("英文文本", "Please confirm your email address.\nSettings will be saved automatically.", 16, Font: "Segoe UI"),
    new("数字小数", "2026-12-16 08:30:05\n1,234.56 +7.89%", 14, Font: "Arial", ClearType: true),
    new("贴边选区", "提取图片中的文字", 14, Padding: 0),
    new("短词", "复制", 16, Padding: 1),
    new("单行长句", "截图后可以添加文字、矩形、箭头或马赛克，也可以直接复制到剪贴板。", 14),
    new("空白选区", "", 16)
};
if (layout)
{
    samples = new[]
    {
        new Sample("多行小字", "正在为你安装更新，请稍候。\n完成后系统将自动重启。\n你可以在设置中修改重启时间。\n安装进度 89%\n预计还需要不到一分钟。", 13, ClearType: true, LineGap: 5),
        new Sample("不同底色", "下午有空吗？\n四点后有时间\n一起去公园吧。\n好的，门口见。", 16, CanvasWidth: 720, CanvasHeight: 420, Chat: true),
        new Sample("普通窗口", "常用设置\n保存文件到下载目录\n启动时自动检查更新\n显示任务栏通知", 16, CanvasWidth: 1280, CanvasHeight: 720),
        new Sample("深色窗口", "新建文件夹\n最近访问的项目\n固定到快速访问\n管理存储空间", 14, 0xf8fafc, 0x1c2333, CanvasWidth: 1440, CanvasHeight: 900),
        new Sample("高分屏", "会议邀请\n每周例会\n时间 14:30\n地点 三楼会议室", 18, CanvasWidth: 2560, CanvasHeight: 1440),
        new Sample("深色空白", "", 16, Bg: 0x242424, CanvasWidth: 1024, CanvasHeight: 640)
    };
}
if (extended)
{
    string[] cases =
    {
        "截图工具已在后台运行，按 Alt+A 开始截图。",
        "周五下午 14:30 准时出发。\n请提前五分钟到地铁站 B 口。",
        "文件名：CommandAShot-0.3.0-source.zip",
        "github.com/MrTangLuyao/sniplite",
        "09:05:12   +0.25%   1,234.50",
        "备用邮箱  support+11@example.org",
        "保存图片  Ctrl+S\n重做  Ctrl+Shift+Z",
        "微信截图识别文字，支持中英混排和标点。",
        "先选择一个窗口，再点击右下角的完成按钮",
        "订单详情：SN-20261218-B7Q5",
        "C:\\Program Files\\Tools\\bin\\app.exe",
        "点击“确定”后，设置将自动生效。"
    };
    samples = cases.SelectMany((value,index) =>
        new[]{11,13,15,18,23}.Select(size => new Sample($"扩展 {index+1}-{size}",value,size,
            size is 13 or 18 ? 0xf3f3f3 : 0x343a42, size is 13 or 18 ? 0x1c1d20 : 0xf4f6f8,
            Padding: size == 15 ? 2 : 10, ClearType: size is 11 or 18))).ToArray();
}
int total = 0, edits = 0, rawTotal = 0, rawEdits = 0, exact = 0, invalidBoxes = 0, falsePositives = 0;
List<long> times = new();
Dictionary<string, int> engines = new();
foreach (Sample s in samples)
{
    using var image = Render(s);
    var watch = Stopwatch.StartNew();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var task = (Task)recognize.Invoke(null, new object?[] { image, language, timeout.Token })!;
    await task.WaitAsync(timeout.Token);
    watch.Stop();
    times.Add(watch.ElapsedMilliseconds);
    object outcome = Get(task, "Result");
    string tag = (string)Get(outcome, "LanguageTag");
    engines[tag] = engines.GetValueOrDefault(tag) + 1;
    // The overlay copies the detected blocks in order, falling back to Text only when no boxes exist.
    object[] blocks = ((IEnumerable)Get(outcome, "Blocks")).Cast<object>().ToArray();
    string actual = blocks.Length == 0 ? (string)Get(outcome, "Text")
        : string.Join("\n", blocks.Select(b => (string)Get(b, "Text")));
    actual = actual.ReplaceLineEndings("\n");
    foreach (object block in blocks)
    {
        var box = (RectangleF)Get(block, "Bounds");
        if (!(box.Width > 0 && box.Height > 0 && box.X >= 0 && box.Y >= 0 &&
              box.Right <= image.Width + .01f && box.Bottom <= image.Height + .01f)) invalidBoxes++;
    }
    var expectedChars = Compact(s.Text);
    int distance = Distance(expectedChars, Compact(actual));
    int rawDistance = Distance(s.Text, actual);
    edits += distance;
    total += expectedChars.Length;
    rawEdits += rawDistance;
    rawTotal += s.Text.Length;
    if (s.Text.Length == 0 && actual.Length != 0) falsePositives++;
    if (s.Text.Length != 0 && rawDistance == 0) exact++;
    Console.WriteLine($"[{s.Name}] {image.Width}x{image.Height}, {tag}, {watch.ElapsedMilliseconds} ms, edits={distance}/{expectedChars.Length}, raw={rawDistance}/{s.Text.Length}");
    Console.WriteLine($"  原文  {s.Text.Replace("\n", " ↵ ")}");
    Console.WriteLine($"  实际  {actual.Replace("\n", " ↵ ")}");
}
var warm = times.Skip(1).Order().ToArray();
Console.WriteLine("Language tags: " + string.Join(", ", engines.Select(p => $"{p.Key}={p.Value}")));
Console.WriteLine($"CER (excluding whitespace)={edits}/{total} ({(double)edits / total:P2}), raw CER={rawEdits}/{rawTotal} ({(double)rawEdits / rawTotal:P2})");
Console.WriteLine($"Exact (non-blank)={exact}/{samples.Count(s => s.Text.Length > 0)}, blank false positives={falsePositives}, invalid boxes={invalidBoxes}");
Console.WriteLine($"First={times[0]} ms, subsequent median={warm[warm.Length/2]} ms, total={times.Sum()} ms");
return invalidBoxes > 0 || falsePositives > 0 || edits >= total ? 1 : 0;

static object Get(object item, string property) => item.GetType().GetProperty(property)!.GetValue(item)!;
static string Compact(string text) => new(text.Where(c => !char.IsWhiteSpace(c)).ToArray());

static int Distance(string a, string b)
{
    int[] row = Enumerable.Range(0, b.Length + 1).ToArray();
    for (int i = 1; i <= a.Length; i++)
    {
        int diagonal = row[0];
        row[0] = i;
        for (int j = 1; j <= b.Length; j++)
        {
            int old = row[j];
            row[j] = Math.Min(Math.Min(row[j - 1], old) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
            diagonal = old;
        }
    }
    return row[^1];
}

static Bitmap Render(Sample s)
{
    var bg = Color.FromArgb(s.Bg | unchecked((int)0xff000000));
    using var bitmap = new Bitmap(s.CanvasWidth ?? 1600, s.CanvasHeight ?? 240, PixelFormat.Format32bppPArgb);
    bitmap.SetResolution(96, 96);
    using (var g = Graphics.FromImage(bitmap))
    using (var font = new Font(s.Font, s.Size, FontStyle.Regular, GraphicsUnit.Pixel))
    using (var brush = new SolidBrush(Color.FromArgb(s.Fg | unchecked((int)0xff000000))))
    {
        g.TextRenderingHint = s.ClearType ? TextRenderingHint.ClearTypeGridFit : TextRenderingHint.AntiAliasGridFit;
        g.Clear(s.Chat ? Color.FromArgb(237, 237, 237) : bg);
        string[] lines = s.Text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int x = 32;
            int y = 32 + i * (s.Size + s.LineGap);
            if (s.CanvasHeight.HasValue)
            {
                y = (i+1) * bitmap.Height / (lines.Length + 1);
                x = i % 2 == 0 ? 32 : bitmap.Width - 218;
            }
            if (s.Chat)
            {
                using var plate = new SolidBrush(i % 2 == 0 ? Color.White : Color.FromArgb(149, 236, 105));
                g.FillRectangle(plate, x - 15, y - 9, 160, 40);
            }
            g.DrawString(line, font, brush, x, y, StringFormat.GenericTypographic);
        }
    }
    if (s.CanvasWidth.HasValue) return (Bitmap)bitmap.Clone();
    if (s.Text.Length == 0) return bitmap.Clone(new Rectangle(0, 0, 320, 80), bitmap.PixelFormat);
    int left = bitmap.Width, right = 0, top = bitmap.Height, bottom = 0;
    for (int y = 0; y < bitmap.Height; y++)
    for (int x = 0; x < bitmap.Width; x++)
    {
        if (bitmap.GetPixel(x, y).ToArgb() == bg.ToArgb()) continue;
        left = Math.Min(left, x); right = Math.Max(right, x);
        top = Math.Min(top, y); bottom = Math.Max(bottom, y);
    }
    var crop = Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    crop.Inflate(s.Padding, s.Padding);
    if (!new Rectangle(Point.Empty, bitmap.Size).Contains(crop)) throw new InvalidOperationException(s.Name);
    return bitmap.Clone(crop, bitmap.PixelFormat);
}

record Sample(string Name, string Text, int Size, int Fg = 0x252525, int Bg = 0xffffff, int Padding = 12,
              string Font = "Microsoft YaHei UI", bool ClearType = false, int? CanvasWidth = null,
              int? CanvasHeight = null, int LineGap = 12, bool Chat = false);
