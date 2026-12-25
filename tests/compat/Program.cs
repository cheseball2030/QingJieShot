using System.Reflection;
using CommandAShot.Core;
using CommandAShot.Windows;

const string TestMismatch = "SHOT_TEST_MISMATCH";
if (args.SequenceEqual(new[] { "--translate-local" }))
{
    if (Environment.GetEnvironmentVariable(TestMismatch) == "1")
    {
        // Only alter the manifest in this isolated test worker, never a Chrome file.
        var field = typeof(Kit).GetField("Files", BindingFlags.NonPublic | BindingFlags.Static)!;
        var files = (Dictionary<string, (int Size, string Digest)>)field.GetValue(null)!;
        const string fixture = @"en_zh_nmt\encoder_0.tflite";
        files[fixture] = (files[fixture].Size, new string('0', 64));
    }
    return ChromeTranslation.RunWorker();
}

static void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
    Console.WriteLine($"OK  {label}");
}

var root = Path.Combine(AppContext.BaseDirectory, "mock-" + Guid.NewGuid().ToString("N"));
var lib = Path.Combine(root, "lib");
var engine = Path.Combine(lib, "2025.11.24.0", "TranslateKitFiles");
var models = Path.Combine(root, "models", "en_zh");
var model = Path.Combine(models, "2024.10.8.1");
void Expect(string fragment) => Check(Kit.CheckLayout(root)?.Contains(fragment) == true, fragment);
Expect("尚未安装 Chrome");
try
{
    Directory.CreateDirectory(Path.Combine(lib, "2000.1.2.3"));
    Expect("引擎版本不兼容");
    Directory.CreateDirectory(engine);
    Expect("引擎文件缺失");
    File.WriteAllBytes(Path.Combine(engine, "libtranslatekit.dll"), Array.Empty<byte>());
    Expect("尚未安装中英语言包");
    Directory.CreateDirectory(Path.Combine(models, "2000.1.2.3"));
    Expect("语言包版本不兼容");
    Directory.CreateDirectory(model);
    Expect("语言包文件缺失");
}
finally
{
    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
}

try
{
    await ChromeTranslation.CheckCompatibilityAsync(new CancellationToken(true));
    throw new InvalidOperationException("取消后仍在检测");
}
catch (OperationCanceledException) { Console.WriteLine("OK  取消检测"); }

var check = await ChromeTranslation.CheckCompatibilityAsync(default);
if (Kit.PackageIssue() is { } missing)
{
    Check(!check.Ok && check.Message == missing, missing);
    return 0;
}
Check(check.Ok, check.Message);
var actual = await ChromeTranslation.TranslateBlocksAsync(
    new[] { new TranslationInput("a", "Open settings"), new TranslationInput("b", "https://example.org/") },
    new TranslationTarget("zh", "中文", "Chinese"), default);
Check(actual["a"].Contains("设置") && actual["b"] == "https://example.org/", "本地翻译及网址保留");
Environment.SetEnvironmentVariable(TestMismatch, "1");
var rejected = await ChromeTranslation.CheckCompatibilityAsync(default);
Check(!rejected.Ok && rejected.Message.Contains("语言包文件损坏"), rejected.Message);
return 0;
