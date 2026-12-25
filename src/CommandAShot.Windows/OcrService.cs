using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommandAShot.Core;

namespace CommandAShot.Windows;

public static class OcrService
{
    private sealed record PreparedImage(Bitmap Bitmap, double Scale) : IDisposable
    {
        public void Dispose()
        {
            Bitmap.Dispose();
        }
    }

    internal static int MaxImageDimension
    {
        get
        {
            using var apartment = new WindowsOcr.Apartment();
            using var statics = WindowsOcr.Statics();
            return statics.Number(6);
        }
    }

    public static IReadOnlyList<OcrLanguage> GetLanguages()
    {
        try
        {
            using var apartment = new WindowsOcr.Apartment();
            using var statics = WindowsOcr.Statics();
            using var languages = statics.Object(7);
            int count = languages.Number(7);
            var result = new List<OcrLanguage>(count);
            for (int i = 0; i < count; i++)
            {
                using var language = languages.At(i);
                result.Add(new OcrLanguage(language.Text(6), language.Text(7)));
            }
            return result.OrderBy(x => x.DisplayName, StringComparer.CurrentCulture).ToArray();
        }
        catch (Exception) { return Array.Empty<OcrLanguage>(); }
    }

    public static async Task<OcrOutcome> RecognizeAsync(Bitmap image, string? preferredLanguageTag, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
#if !LITE
        // A specific language is an explicit request for the corresponding Windows engine.
        if (string.IsNullOrEmpty(preferredLanguageTag))
        {
            try
            {
                OcrOutcome result = await Task.Run(() => LocalOcr.Read(image, cancellationToken), cancellationToken).ConfigureAwait(false);
                if (result.Blocks.Count != 0) return result;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                // A missing native runtime or an unsupported CPU must not break screenshots.
                Debug.WriteLine(error);
            }
        }
#endif
        return await RecognizeWindowsAsync(image, preferredLanguageTag, cancellationToken).ConfigureAwait(false);
    }

    internal static Task<OcrOutcome> RecognizeWindowsAsync(Bitmap image, string? preferredLanguageTag, CancellationToken cancellationToken) =>
        Task.Run(() => ReadWindows(image, preferredLanguageTag, cancellationToken), cancellationToken);

    private static OcrOutcome ReadWindows(Bitmap image, string? preferredLanguageTag, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();
        using var apartment = new WindowsOcr.Apartment();
        using var statics = WindowsOcr.Statics();
        using var prepared = Prepare(image, statics.Number(6));
        using var software = WindowsOcr.SoftwareBitmap(prepared.Bitmap);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<WindowsOcr.Result>();
        void Try(Func<WindowsOcr.Com> create)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var engine = create();
                if (engine.Ptr == 0) return;
                using var language = engine.Object(7);
                string tag = language.Text(6);
                if (seen.Add(tag))
                    results.Add(WindowsOcr.Recognize(engine, tag, software, token));
            }
            catch (OperationCanceledException) { throw; }
            catch (TimeoutException) { throw; }
            catch (Exception error) when (error is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException) { Debug.WriteLine(error); }
        }
        if (!string.IsNullOrWhiteSpace(preferredLanguageTag))
            Try(() => WindowsOcr.Preferred(statics, preferredLanguageTag));
        if (results.Count == 0)
        {
            Try(() => statics.Object(10));
            using var languages = statics.Object(7);
            int count = languages.Number(7);
            var groups = new HashSet<string>();
            for (int i = 0; i < count && seen.Count < 6; i++)
            {
                using var language = languages.At(i);
                if (groups.Add(ScriptGroup(language.Text(6))))
                    Try(() => statics.Call(9, language.Ptr));
            }
        }
        if (results.Count == 0) throw new OcrUnavailableException("请检查 Windows OCR 语言包。");
        var best = results.OrderByDescending(x => Score(x.Text, x.Language)).ThenByDescending(x => x.Text.Length).First();
        var blocks = BuildBlocks(best, prepared.Scale, image.Width, image.Height);
        string text = blocks.Count == 0 ? best.Text : string.Join(Environment.NewLine, blocks.Select(b => b.Text));
        return new OcrOutcome(OcrTextNormalizer.Normalize(text), best.Language, stopwatch.ElapsedMilliseconds, blocks);
    }

    private static IReadOnlyList<OcrTextBlock> BuildBlocks(WindowsOcr.Result result, double scale, int imageWidth, int imageHeight)
    {
        List<(string Text, RectangleF Bounds, IReadOnlyList<OcrWordBox> Words)> list = new List<(string Text, RectangleF Bounds, IReadOnlyList<OcrWordBox> Words)>();
        foreach (WindowsOcr.Line line in result.Lines)
        {
            string text = System.Text.RegularExpressions.Regex.Replace((line.Text ?? string.Empty).Trim(),
                @"(?<=[\u3400-\u9fff]) +(?=[\u3400-\u9fff])", "");
            if (text.Length == 0)
            {
                continue;
            }
            List<OcrWordBox> list2 = new List<OcrWordBox>();
            foreach (WindowsOcr.Word word in line.Words)
            {
                string text2 = (word.Text ?? string.Empty).Trim();
                if (text2.Length != 0)
                {
                    RectangleF bounds = ToCropRect(word.BoundingRect, scale, imageWidth, imageHeight);
                    if (!(bounds.Width < 1f) && !(bounds.Height < 1f))
                    {
                        list2.Add(new OcrWordBox(text2, bounds));
                    }
                }
            }
            if (list2.Count != 0)
            {
                RectangleF item = Union(list2.Select((OcrWordBox word) => word.Bounds));
                if (!(item.Width < 2f) && !(item.Height < 2f))
                {
                    list.Add((text, item, list2));
                }
            }
        }
        (string, RectangleF, IReadOnlyList<OcrWordBox>)[] array = (from block in list
                                                                   orderby MathF.Round(block.Bounds.Top / 3f), block.Bounds.Left
                                                                   select block).ToArray();
        List<OcrTextBlock> list3 = new List<OcrTextBlock>(array.Length);
        for (int i = 0; i < array.Length; i++)
        {
            (string, RectangleF, IReadOnlyList<OcrWordBox>) tuple = array[i];
            list3.Add(new OcrTextBlock($"L{i + 1:000}", tuple.Item1, tuple.Item2, tuple.Item3));
        }
        return list3;
    }

    private static RectangleF Union(IEnumerable<RectangleF> boxes)
    {
        bool flag = true;
        float num = 0f;
        float num2 = 0f;
        float num3 = 0f;
        float num4 = 0f;
        foreach (RectangleF box in boxes)
        {
            if (flag)
            {
                num = box.Left;
                num2 = box.Top;
                num3 = box.Right;
                num4 = box.Bottom;
                flag = false;
            }
            else
            {
                num = Math.Min(num, box.Left);
                num2 = Math.Min(num2, box.Top);
                num3 = Math.Max(num3, box.Right);
                num4 = Math.Max(num4, box.Bottom);
            }
        }
        if (!flag)
        {
            return RectangleF.FromLTRB(num, num2, num3, num4);
        }
        return RectangleF.Empty;
    }

    private static RectangleF ToCropRect(RectangleF rect, double scale, int imageWidth, int imageHeight)
    {
        if (scale <= 0.0 || !double.IsFinite(scale))
        {
            scale = 1.0;
        }
        float value = (float)(rect.X / scale);
        float value2 = (float)(rect.Y / scale);
        float value3 = (float)((rect.X + rect.Width) / scale);
        float value4 = (float)((rect.Y + rect.Height) / scale);
        value = Math.Clamp(value, 0f, imageWidth);
        value2 = Math.Clamp(value2, 0f, imageHeight);
        value3 = Math.Clamp(value3, 0f, imageWidth);
        value4 = Math.Clamp(value4, 0f, imageHeight);
        return RectangleF.FromLTRB(value, value2, Math.Max(value, value3), Math.Max(value2, value4));
    }

    private static PreparedImage Prepare(Bitmap image, int maxImageDimension)
    {

        double num = (double)image.Width * (double)image.Height;
        double num2 = Math.Min((num < 250000.0) ? 3.0 : ((num < 1200000.0) ? 2.0 : ((num < 2400000.0) ? 1.5 : 1.0)), Math.Min((double)maxImageDimension / (double)image.Width, (double)maxImageDimension / (double)image.Height));
        if (!double.IsFinite(num2) || num2 <= 0.0)
        {
            num2 = 1.0;
        }
        if (Math.Abs(num2 - 1.0) < 0.01)
        {
            return new PreparedImage((Bitmap)image.Clone(), 1.0);
        }
        int width = Math.Max(1, (int)Math.Round((double)image.Width * num2));
        int height = Math.Max(1, (int)Math.Round((double)image.Height * num2));
        Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.DrawImage(image, 0, 0, width, height);
        return new PreparedImage(bitmap, num2);
    }

    private static int Score(string text, string languageTag)
    {
        int num = 0;
        int num2 = 0;
        foreach (char c in text)
        {
            if (char.IsLetter(c))
            {
                num++;
                if (MatchesScript(c, languageTag))
                {
                    num2++;
                }
            }
            else if (char.IsDigit(c))
            {
                num++;
            }
        }
        if (num2 >= 2 && languageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            // The Chinese model can read English too. Count its Latin letters in mixed text;
            // otherwise a Latin-only result can win even when entire Chinese rows are missing.
            num2 += text.Count(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z');
        }
        return num2 * 3 + num;
    }

    private static string ScriptGroup(string tag)
    {
        if (IsCyrillicTag(tag))
        {
            return "cyrillic";
        }
        if (tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return "han";
        }
        if (tag.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
        {
            return "japanese";
        }
        if (tag.StartsWith("ko", StringComparison.OrdinalIgnoreCase))
        {
            return "hangul";
        }
        if (tag.StartsWith("ar", StringComparison.OrdinalIgnoreCase))
        {
            return "arabic";
        }
        return "latin";
    }

    private static bool MatchesScript(char c, string tag)
    {
        if (IsCyrillicTag(tag))
        {
            if (c >= 'Ѐ')
            {
                return c <= 'ӿ';
            }
            return false;
        }
        if (tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return IsHan(c);
        }
        if (tag.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
        {
            if (!IsHan(c))
            {
                if (c >= '\u3040')
                {
                    return c <= 'ヿ';
                }
                return false;
            }
            return true;
        }
        if (tag.StartsWith("ko", StringComparison.OrdinalIgnoreCase))
        {
            if (c >= '가')
            {
                return c <= '\ud7af';
            }
            return false;
        }
        if (tag.StartsWith("ar", StringComparison.OrdinalIgnoreCase))
        {
            if (c >= '\u0600')
            {
                return c <= 'ۿ';
            }
            return false;
        }
        if ((c < 'A' || c > 'Z') && (c < 'a' || c > 'z'))
        {
            if (c >= 'À')
            {
                return c <= 'ɏ';
            }
            return false;
        }
        return true;
    }

    private static bool IsCyrillicTag(string tag)
    {
        if (!tag.StartsWith("ru", StringComparison.OrdinalIgnoreCase) && !tag.StartsWith("uk", StringComparison.OrdinalIgnoreCase) && !tag.StartsWith("bg", StringComparison.OrdinalIgnoreCase))
        {
            return tag.StartsWith("sr", StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    private static bool IsHan(char c)
    {
        if (c < '㐀' || c > '鿿')
        {
            if (c >= '豈')
            {
                return c <= '\ufaff';
            }
            return false;
        }
        return true;
    }
}





