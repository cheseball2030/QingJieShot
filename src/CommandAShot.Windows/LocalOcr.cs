using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace CommandAShot.Windows;

/// <summary>Offline, horizontal screen text. Model bytes are embedded so upgrades are atomic.</summary>
internal sealed class LocalOcr : IDisposable
{
    private static LocalOcr? _engine;
    private static readonly SemaphoreSlim Gate = new(1);
    private static readonly Timer IdleTimer = new(_ => ReleaseIdle());
    private const int KeepAliveMs = 90_000;
    private static long _lastUsed;
    private readonly InferenceSession detector;
    private readonly InferenceSession reader;
    private readonly string[] alphabet;

    // Use the inbox Windows runtime only. Binding an older ABI can fail inside the
    // unmanaged entry point, so check availability before the managed wrapper starts.
    static unsafe LocalOcr()
    {
        nint handle = NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "onnxruntime.dll"));
        try
        {
            var getBase = (delegate* unmanaged<nint>)NativeLibrary.GetExport(handle, "OrtGetApiBase");
            nint apiBase = getBase();
            if (apiBase == 0 || ((delegate* unmanaged<uint,nint>)Marshal.ReadIntPtr(apiBase))(17) == 0)
                throw new PlatformNotSupportedException("需要 Windows ONNX Runtime 1.17 或更高版本");
            NativeLibrary.SetDllImportResolver(typeof(InferenceSession).Assembly,
                (name, _, _) => name is "onnxruntime" or "onnxruntime.dll" ? handle : IntPtr.Zero);
        }
        catch { NativeLibrary.Free(handle); throw; }
    }

    private LocalOcr()
    {
        using var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Min(4, Math.Max(1, Environment.ProcessorCount / 2)),
            InterOpNumThreads = 1,
            EnableCpuMemArena = false,
            EnableMemoryPattern = false
        };
        // A tray program shouldn't consume CPU while waiting for the next screenshot.
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        detector = Load("det", options);
        try { reader = Load("rec", options); }
        catch { detector.Dispose(); throw; }
        var symbols = reader.ModelMetadata.CustomMetadataMap["character"].TrimEnd('\n', '\r').Split('\n');
        alphabet = new[] { "" }.Concat(symbols.Select(s => s.TrimEnd('\r'))).Append(" ").ToArray();
    }

    private static InferenceSession Load(string kind, SessionOptions options)
    {
        using var stream = typeof(LocalOcr).Assembly.GetManifestResourceStream($"{kind}.br")
            ?? throw new InvalidDataException("缺少本地 OCR 模型");
        using var decoder = new BrotliStream(stream, CompressionMode.Decompress);
        // Both models are bundled. Decode into the final byte array with no intermediate file.
        byte[] data = GC.AllocateUninitializedArray<byte>(kind == "det" ? 2655605 : 5824239);
        decoder.ReadExactly(data);
        if (decoder.ReadByte() != -1) throw new InvalidDataException("模型大小不匹配");
        return new InferenceSession(data, options);
    }

    public void Dispose()
    {
        detector.Dispose();
        reader.Dispose();
    }

    private static void ReleaseIdle()
    {
        if (!Gate.Wait(0)) return;
        try
        {
            if (_engine == null || Environment.TickCount64 - _lastUsed < KeepAliveMs) return;
            _engine.Dispose();
            _engine = null;
        }
        finally { Gate.Release(); }
    }

    internal static OcrOutcome Read(Bitmap image, CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        Gate.Wait(token);
        try
        {
            var engine = _engine ??= new LocalOcr();
            token.ThrowIfCancellationRequested();
            var boxes = engine.Detect(image, token);
            var blocks = new List<OcrTextBlock>();
            foreach (var rect in InReadingOrder(boxes))
            {
                token.ThrowIfCancellationRequested();
                var line = engine.Decode(image, rect);
                if (line.Score < 0.54 || string.IsNullOrWhiteSpace(line.Text)) continue;
                blocks.Add(new OcrTextBlock($"L{blocks.Count + 1:000}", line.Text, rect, line.Words));
            }
            return new OcrOutcome(string.Join(Environment.NewLine, blocks.Select(b => b.Text)),
                "PP-OCRv6", timer.ElapsedMilliseconds, blocks);
        }
        finally
        {
            _lastUsed = Environment.TickCount64;
            IdleTimer.Change(KeepAliveMs + 500, Timeout.Infinite);
            Gate.Release();
        }
    }

    private static IEnumerable<Rectangle> InReadingOrder(List<Rectangle> boxes)
    {
        // Cluster boxes by vertical overlap before sorting columns left-to-right.
        boxes.Sort((a, b) => a.Top.CompareTo(b.Top));
        while (boxes.Count > 0)
        {
            var first = boxes[0];
            var row = boxes.Where(b => first.Bottom - b.Top >= 0.5f * Math.Min(first.Height, b.Height)
                && b.Height < first.Height * 2).OrderBy(b => b.Left).ToArray();
            foreach (var part in row)
            {
                boxes.Remove(part);
                yield return part;
            }
        }
    }

    private List<Rectangle> Detect(Bitmap image, CancellationToken token)
    {
        int w = image.Width, h = image.Height;
        float scale = Math.Min(3f, Math.Min(1856f / Math.Max(w,h), MathF.Sqrt(2100000f / (w * (float)h))));
        int width = Math.Max(1, (int)Math.Round(w * scale)), height = Math.Max(1, (int)Math.Round(h * scale));
        // Padding helps when a selection is only one line tall or touches the glyphs.
        int cols = (width + 63) / 32 * 32, rows = (height + 63) / 32 * 32;
        int dx = (cols - width) / 2, dy = (rows - height) / 2;
        var tensor = TensorFor(image, new Rectangle(0, 0, w, h), width, height, cols, rows, dx, dy);
        using var output = detector.Run(new[] { NamedOnnxValue.CreateFromTensor(detector.InputNames[0], tensor) });
        var prob = (DenseTensor<float>)output.First().AsTensor<float>();
        if (prob.Length != rows * cols) throw new InvalidDataException("检测模型输出尺寸不正确");
        var pixels = prob.Buffer.Span;
        var mask = new bool[pixels.Length];
        for (int i = 0; i < pixels.Length; ++i) mask[i] = pixels[i] >= 0.30f;
        var queue = new int[pixels.Length];
        var result = new List<Rectangle>();
        for (int i = 0; i < mask.Length && result.Count < 1000; i++)
        {
            if (!mask[i]) continue;
            token.ThrowIfCancellationRequested();
            queue[0] = i;
            mask[i] = false;
            int n = 1, minX = cols, maxX = 0, minY = rows, maxY = 0;
            float sum = 0;
            for (int j = 0; j < n; ++j)
            {
                int p = queue[j], x = p % cols, y = p / cols;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                sum += pixels[p];
                for (int yy = Math.Max(y-1, 0); yy <= Math.Min(y+1, rows-1); yy++)
                for (int xx = Math.Max(x-1, 0); xx <= Math.Min(x+1, cols-1); xx++)
                {
                    int k = yy * cols + xx;
                    if (!mask[k]) continue;
                    mask[k] = false;
                    queue[n++] = k;
                }
            }
            int bw = maxX + 1 - minX, bh = maxY + 1 - minY;
            if (bw < 3 || bh < 3 || n < 14 || sum / n < .54f || sum / (bw * bh) < .28f) continue;
            // Expand the high-confidence center of each text line into a glyph box.
            float margin = 0.78f * bw * bh / (bw + bh);
            var rect = Rectangle.FromLTRB(
                Math.Max(0, (int)Math.Floor((minX - dx - margin) / scale)),
                Math.Max(0, (int)Math.Floor((minY - dy - margin) / scale)),
                Math.Min(w, (int)Math.Ceiling((maxX + 1 - dx + margin) / scale)),
                Math.Min(h, (int)Math.Ceiling((maxY + 1 - dy + margin) / scale)));
            if (rect.Width >= 3 && rect.Height >= 3) result.Add(rect);
        }
        return result;
    }

    private sealed record Line(string Text, float Score, List<OcrWordBox> Words);

    private Line Decode(Bitmap image, Rectangle rect)
    {
        int width = Math.Clamp((int)Math.Ceiling(48.0 * rect.Width / rect.Height), 8, 2400);
        int cols = Math.Max(320, (width + 7) / 8 * 8);
        var tensor = TensorFor(image, rect, width, 48, cols, 48, 0, 0);
        using var output = reader.Run(new[] { NamedOnnxValue.CreateFromTensor(reader.InputNames[0], tensor) });
        var scores = (DenseTensor<float>)output.First().AsTensor<float>();
        int frames = scores.Dimensions[1], classes = scores.Dimensions[2];
        if (classes != alphabet.Length)
            throw new InvalidDataException($"识别字典与模型不匹配 {classes}/{alphabet.Length}");
        var data = scores.Buffer.Span;
        var text = new StringBuilder();
        var tokens = new List<(string Text, float X)>();
        int previous = 0;
        float total = 0;
        for (int t = 0; t < frames; t++)
        {
            var frame = data.Slice(t * classes, classes);
            int best = 0;
            float score = frame[0];
            for (int i = 1; i < classes; i++)
                if (frame[i] > score) { score = frame[i]; best = i; }
            if (best != 0 && best != previous)
            {
                text.Append(alphabet[best]);
                tokens.Add((alphabet[best], Math.Min(rect.Right, rect.Left + rect.Width * (t + .5f) * cols / (frames * width))));
                total += score;
            }
            previous = best;
        }
        var words = new List<OcrWordBox>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Text == " ") continue;
            float left = i == 0 ? rect.Left : (tokens[i-1].X + tokens[i].X) / 2;
            float right = i == tokens.Count - 1 ? rect.Right : (tokens[i].X + tokens[i+1].X) / 2;
            if (right > left) words.Add(new OcrWordBox(tokens[i].Text, RectangleF.FromLTRB(left, rect.Top, right, rect.Bottom)));
        }
        return new Line(text.ToString().Trim(), total / Math.Max(tokens.Count, 1), words);
    }

    private static unsafe DenseTensor<float> TensorFor(Bitmap source, Rectangle crop, int width,
        int height, int cols, int rows, int dx, int dy)
    {
        using var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(scaled))
        using (var attr = new ImageAttributes())
        {
            attr.SetWrapMode(WrapMode.TileFlipXY);
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(source, new Rectangle(0, 0, width, height), crop.X, crop.Y, crop.Width, crop.Height, GraphicsUnit.Pixel, attr);
        }
        int plane = rows * cols;
        var tensor = new DenseTensor<float>(new[] { 1, 3, rows, cols });
        var values = tensor.Buffer.Span;
        var bits = scaled.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, scaled.PixelFormat);
        try
        {
            if (dx > 0)
            {
                // Fill detector padding with the corner color, avoiding artificial dark borders.
                byte* p = (byte*)bits.Scan0;
                for (int c = 0; c < 3; c++) values.Slice(c * plane, plane).Fill(p[c] / 127.5f - 1f);
            }
            for (int y = 0; y < height; y++)
            {
                byte* p = (byte*)bits.Scan0 + y * bits.Stride;
                int pos = (y + dy) * cols + dx;
                for (int x = 0; x < width; x++, pos++, p += 4)
                {
                    values[pos] = p[0] / 127.5f - 1f;
                    values[pos + plane] = p[1] / 127.5f - 1f;
                    values[pos + plane * 2] = p[2] / 127.5f - 1f;
                }
            }
        }
        finally { scaled.UnlockBits(bits); }
        return tensor;
    }
}

