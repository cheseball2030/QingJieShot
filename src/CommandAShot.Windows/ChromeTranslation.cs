using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommandAShot.Core;

namespace CommandAShot.Windows;

// Never load a third-party translator into the tray process. No screenshots,
// credentials, temporary text files or translation content on the command line.
internal static class ChromeTranslation
{
    private sealed record Batch(bool FromEnglish, string[] Lines);
    internal static bool Available => Kit.IsInstalled;
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private const string Missing = "本机缺少兼容的 Chrome 中英组件，请在托盘设置中切换翻译服务。";
    private const string UnsafePath = "离线组件路径异常，已停止加载。";
    private const string Denied = "无法读取离线组件，请检查文件权限。";
    private const string Incomplete = "离线组件文件缺失，请在 Chrome 中检查中英语言包。";
    private const string Blocked = "无法启动离线翻译进程，请检查应用权限。";

    // Exercise both actual translators through the same isolated path as the
    // screenshot command. No settings, credentials or online providers are used.
    internal static async Task<(bool Ok, string Message)> CheckCompatibilityAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            string? issue = await Task.Run(Kit.PackageIssue, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (issue != null) return (false, issue);
            var zh = await RunBatchAsync(new Batch(true, new[] { "Open settings" }), token).ConfigureAwait(false);
            if (!zh[0].Contains("设置")) return (false, "英译中自检失败，请检查离线语言包。");
            var en = await RunBatchAsync(new Batch(false, new[] { "打开设置" }), token).ConfigureAwait(false);
            if (!en[0].Contains("settings", StringComparison.OrdinalIgnoreCase))
                return (false, "中译英自检失败，请检查离线语言包。");
            return (true, "离线翻译可用，英译中和中译英均已通过。");
        }
        catch (Kit.UnsafePathException) { return (false, UnsafePath); }
        catch (UnauthorizedAccessException) { return (false, Denied); }
        catch (System.ComponentModel.Win32Exception) { return (false, Blocked); }
        catch (IOException) { return (false, "读取离线组件失败，请关闭占用文件的程序后重试。"); }
        catch (JsonException) { return (false, "离线翻译进程未返回有效结果。"); }
        catch (InvalidOperationException ex) { return (false, ex.Message); }
    }

    internal static int RunWorker()
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 1;
        try
        {
            using var input = Console.OpenStandardInput();
            var batch = JsonSerializer.Deserialize<Batch>(input);
            if (batch?.Lines == null || batch.Lines.Length is < 1 or > 100 ||
                batch.Lines.Any(string.IsNullOrWhiteSpace) || batch.Lines.Sum(x => x.Length) > 6000)
                return 2;
            var translated = Kit.Translate(batch.Lines, batch.FromEnglish);
            using var output = Console.OpenStandardOutput();
            JsonSerializer.Serialize(output, translated);
            return 0;
        }
        // Map errors to fixed exit codes. No native diagnostic or file path is
        // copied into the UI, and an unexpected native exit still fails closed.
        catch (Kit.IntegrityException ex) { return ex.Engine ? 4 : 5; }
        catch (Kit.UnsafePathException) { return 6; }
        catch (FileNotFoundException) { return 7; }
        catch (DirectoryNotFoundException) { return 7; }
        catch (UnauthorizedAccessException) { return 8; }
        catch (Exception) { return 3; }
    }

    internal static async Task<IReadOnlyDictionary<string,string>> TranslateBlocksAsync(
        IReadOnlyList<TranslationInput> blocks, TranslationTarget target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Available) throw new InvalidOperationException(Missing);
        if (target.Id is not ("zh" or "en") || blocks.Any(b => b.Text.Any(c =>
            c is >= '\u3040' and <= '\u30ff' or >= '\uac00' and <= '\ud7af' or >= '\u0400' and <= '\u04ff')))
            throw new InvalidOperationException("离线仅支持中英互译，其他语言请在托盘设置中切换服务。");
        bool fromEnglish = target.Id == "zh";
        var result = blocks.ToDictionary(b => b.Id, b => b.Text, StringComparer.Ordinal);
        var work = blocks.Where(b => !(Uri.TryCreate(b.Text, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https" or "mailto" or "file") &&
            b.Text.Any(c => fromEnglish ? char.IsAsciiLetter(c) : c is >= '\u3400' and <= '\u9fff')).ToArray();
        if (work.Length == 0) return result;

        var lines = await RunBatchAsync(new Batch(fromEnglish, work.Select(b => b.Text).ToArray()), token).ConfigureAwait(false);
        for (int i = 0; i < work.Length; i++) result[work[i].Id] = lines[i];
        return result;
    }

    private static async Task<string[]> RunBatchAsync(Batch batch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo
        {
            FileName = Environment.ProcessPath ?? throw new InvalidOperationException(Missing),
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = Utf8, StandardOutputEncoding = Utf8,
            WorkingDirectory = System.AppContext.BaseDirectory
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.Combine(System.AppContext.BaseDirectory, typeof(ChromeTranslation).Assembly.GetName().Name + ".dll"));
        start.ArgumentList.Add("--translate-local");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var process = Process.Start(start) ?? throw new InvalidOperationException(Missing);
        try
        {
            process.BeginErrorReadLine();
            var read = process.StandardOutput.ReadToEndAsync(timeout.Token);
            string request = JsonSerializer.Serialize(batch);
            await process.StandardInput.WriteAsync(request.AsMemory(), timeout.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            string response = await read.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new InvalidOperationException(process.ExitCode switch
            {
                2 => "离线翻译内容过长，请缩小选区重试。",
                4 => "离线翻译引擎文件损坏或已更改，已停止加载。",
                5 => "中英语言包文件损坏或已更改，已停止加载。",
                6 => UnsafePath,
                7 => Incomplete,
                8 => Denied,
                _ => "离线翻译引擎未正常运行，请检查组件兼容性。"
            });
            var lines = JsonSerializer.Deserialize<string[]>(response);
            if (lines == null || lines.Length != batch.Lines.Length || lines.Any(string.IsNullOrWhiteSpace))
                throw new InvalidOperationException("本地翻译未返回完整译文，请缩小选区重试。");
            return lines;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("本地翻译超时，请缩小选区重试。");
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }
}
