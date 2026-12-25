using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;

namespace CommandAShot.Windows;

/// <summary>Retains final strips plus one uncommitted viewport. No intermediate files.</summary>
internal sealed class ScrollStitcher : IDisposable
{
    internal enum Result { First, Unchanged, Appended, NoMatch, Limit }
    private const int MaxPixels = 16_000_000;
    private const int MaxHeight = 30_000;
    private readonly List<Bitmap> _parts = new();
    private Bitmap? _previous;
    private Profile? _profile;
    private int _start;

    internal int Height { get; private set; }

    // Takes a copy only if accepted. The caller always owns the supplied frame.
    internal Result Add(Bitmap frame)
    {
        if (_previous != null && _previous.Size != frame.Size)
            return Result.NoMatch;
        if (frame.Width * (long)frame.Height > MaxPixels || frame.Height > MaxHeight)
            return Result.Limit;
        var next = new Profile(frame);
        if (_previous == null)
        {
            _previous = (Bitmap)frame.Clone();
            _profile = next;
            Height = frame.Height;
            return Result.First;
        }

        var result = _profile!.Align(next, out int distance, out int top, out int bottom);
        if (result != Result.Appended) return result;
        if (Height + distance > MaxHeight || (long)(Height + distance) * frame.Width > MaxPixels || _parts.Count >= 600)
            return Result.Limit;

        // Cut in the middle of matching content. A fixed header stays on the first
        // strip only and a fixed footer is retained only on the last viewport.
        int cut = Math.Max(_start, (top + bottom) / 2 + distance);
        if (cut > bottom + distance) return Result.NoMatch;
        Bitmap copy = (Bitmap)frame.Clone();
        try
        {
            if (cut > _start)
                _parts.Add(_previous.Clone(new Rectangle(0, _start, frame.Width, cut - _start), PixelFormat.Format32bppPArgb));
        }
        catch
        {
            copy.Dispose();
            throw;
        }
        _previous.Dispose();
        _previous = copy;
        _profile = next;
        _start = cut - distance;
        Height += distance;
        return Result.Appended;
    }

    internal Bitmap Render()
    {
        if (_previous == null) throw new InvalidOperationException("还没有截取到画面");
        var image = new Bitmap(_previous.Width, Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var g = Graphics.FromImage(image);
            int y = 0;
            foreach (var part in _parts)
            {
                g.DrawImageUnscaled(part, 0, y);
                y += part.Height;
            }
            // Earlier strips already cover the top of the last viewport.
            g.SetClip(new Rectangle(0, y, image.Width, Height - y));
            g.DrawImageUnscaled(_previous, 0, y - _start);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var bitmap in _parts) bitmap.Dispose();
        _parts.Clear();
        _previous?.Dispose();
        _previous = null;
        _profile = null;
        Height = _start = 0;
    }

    private sealed class Profile
    {
        private readonly int _w, _h;
        private readonly byte[] _luma;

        // Sample entire scan lines vertically and up to 128 evenly spread columns.
        // Omit the outer edges so a moving scrollbar cannot become a match.
        internal unsafe Profile(Bitmap image)
        {
            int inset = Math.Min(16, image.Width / 16);
            int span = image.Width - inset * 2;
            _w = Math.Min(128, span);
            _h = image.Height;
            _luma = new byte[_w * _h];
            var bits = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly,
                image.PixelFormat == PixelFormat.Format32bppRgb ? PixelFormat.Format32bppRgb : PixelFormat.Format32bppPArgb);
            try
            {
                for (int y = 0; y < _h; ++y)
                {
                    byte* row = (byte*)bits.Scan0 + y * bits.Stride;
                    for (int x = 0; x < _w; ++x)
                    {
                        byte* p = row + 4 * (inset + x * span / _w);
                        _luma[y * _w + x] = (byte)((p[0] + p[1] * 2 + p[2]) >> 2);
                    }
                }
            }
            finally { image.UnlockBits(bits); }
        }

        internal Result Align(Profile next, out int shift, out int first, out int last)
        {
            shift = first = last = 0;
            byte[] a = _luma, b = next._luma;
            int changed = 0, end = _h - 1;
            int sampleStep = Math.Max(1, _h / 400);
            var probes = new List<int>();
            // A probe must have changed in place and have local texture. This excludes
            // stationary chrome and avoids treating long blank lines as evidence.
            for (int y = 1; y < end; y += sampleStep)
            for (int band = 0; band < 4; band++)
            {
                int best = -1, strength = 15;
                int left = Math.Max(1, band * _w / 4);
                int right = Math.Min(_w - 1, (band + 1) * _w / 4);
                for (int x = left; x < right; x++)
                {
                    int p = y * _w + x;
                    if (Math.Abs(a[p] - b[p]) < 16) continue;
                    changed++;
                    int gradient = Math.Max(Math.Abs(b[p] - b[p - _w]), Math.Abs(b[p] - b[p + _w]));
                    gradient = Math.Max(gradient, Math.Max(Math.Abs(b[p] - b[p - 1]), Math.Abs(b[p] - b[p + 1])));
                    if (gradient > strength) { best = p; strength = gradient; }
                }
                if (best >= 0) probes.Add(best);
            }
            if (changed < 12) return Result.Unchanged;
            if (probes.Count < 12) return Result.NoMatch;

            // Vote for both directions to reject a backwards scroll or repeating content.
            int range = _h * 72 / 100;
            var votes = new int[range * 2 + 1];
            var eligible = new int[votes.Length + 1];
            foreach (int p in probes)
            {
                int y = p / _w;
                int upper = Math.Min(range, end - 1 - y);
                int lower = Math.Max(-range, 1 - y);
                eligible[lower + range]++;
                eligible[upper + range + 1]--;
                for (int d = lower; d <= upper; ++d)
                {
                    int q = p + d * _w;
                    if (Math.Abs(a[q] - b[p]) <= 12 &&
                        Math.Abs(a[q - _w] - b[p - _w]) <= 16 &&
                        Math.Abs(a[q + _w] - b[p + _w]) <= 16 &&
                        Math.Abs(a[q - 1] - b[p - 1]) <= 16 &&
                        Math.Abs(a[q + 1] - b[p + 1]) <= 16)
                        votes[d + range]++;
                }
            }
            // Normalize by visible overlap. Without this, a repeated text prefix on
            // many short lines can outvote a perfect longer scroll.
            double bestScore = 0, runnerUp = 0;
            int visible = 0;
            for (int i = 0; i < votes.Length; i++)
            {
                visible += eligible[i];
                if (votes[i] < 10 || votes[i] * 5 < probes.Count) continue;
                double confidence = (double)votes[i] / visible;
                if (confidence > bestScore) { runnerUp = bestScore; bestScore = confidence; shift = i - range; }
                else runnerUp = Math.Max(runnerUp, confidence);
            }
            if (shift <= 0 || bestScore < 0.70 || runnerUp >= bestScore * 0.94) return Result.NoMatch;

            // Verify the proposed offset against all changed pixels, including the
            // backgrounds between strokes, and require evidence over multiple rows.
            int count = 0, good = 0, rows = 0;
            first = _h;
            for (int y = 0; y < _h - shift; ++y)
            {
                int hits = 0;
                for (int x = 0; x < _w; x++)
                {
                    int p = y * _w + x;
                    if (Math.Abs(a[p] - b[p]) < 16) continue;
                    count++;
                    if (Math.Abs(a[p + shift * _w] - b[p]) <= 16) hits++;
                }
                good += hits;
                if (hits == 0) continue;
                rows++;
                first = Math.Min(first, y);
                last = y;
            }
            return rows >= 8 && last - first >= 12 && good * 100 >= count * 78
                ? Result.Appended : Result.NoMatch;
        }
    }
}

