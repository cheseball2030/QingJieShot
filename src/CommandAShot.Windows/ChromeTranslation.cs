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

        var start = new ProcessStartInfo
        {
            FileName = Environment.ProcessPath ?? throw new InvalidOperationException(Missing),
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = Utf8, StandardOutputEncoding = Utf8,
            WorkingDirectory = System.AppContext.BaseDirectory
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.Combine(System.AppContext.BaseDirectory, "CommandAShot.dll"));
        start.ArgumentList.Add("--translate-local");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var process = Process.Start(start) ?? throw new InvalidOperationException(Missing);
        try
        {
            process.BeginErrorReadLine();
            var read = process.StandardOutput.ReadToEndAsync(timeout.Token);
            string request = JsonSerializer.Serialize(new Batch(fromEnglish, work.Select(b => b.Text).ToArray()));
            await process.StandardInput.WriteAsync(request.AsMemory(), timeout.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            if (process.ExitCode != 0) throw new InvalidOperationException(Missing);
            var lines = JsonSerializer.Deserialize<string[]>(await read.ConfigureAwait(false));
            if (lines == null || lines.Length != work.Length || lines.Any(string.IsNullOrWhiteSpace))
                throw new InvalidOperationException("本地翻译未返回完整译文，请缩小选区重试。");
            for (int i = 0; i < work.Length; i++) result[work[i].Id] = lines[i];
            return result;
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
