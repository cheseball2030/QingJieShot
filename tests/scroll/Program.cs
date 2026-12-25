using System;
using System.Drawing;
using System.Drawing.Imaging;
using CommandAShot.Windows;
using R = CommandAShot.Windows.ScrollStitcher.Result;

const int W = 672, H = 512;
foreach (var style in new[] { "text", "dark", "noise", "gradient", "periodic" })
{
    int head = style == "text" ? 52 : 0, foot = style == "text" ? 28 : 0;
    int[] offsets = { 0, 80, 145, 258, 403, 604, 604, 635, 884, 986, 1091 };
    using var page = new Bitmap(W, H + offsets[^1] + 400, PixelFormat.Format32bppPArgb);
    using (var g = Graphics.FromImage(page))
    using (var font = new Font("Microsoft YaHei UI", 16f, GraphicsUnit.Pixel))
    {
        g.Clear(style == "dark" ? Color.FromArgb(28,32,36) : Color.White);
        var random = new Random(12345);
        if (style == "noise")
        {
            for (int i = 0; i < 5500; i++)
            {
                using var brush = new SolidBrush(Color.FromArgb(random.Next(256), random.Next(256), random.Next(256)));
                g.FillRectangle(brush, random.Next(W), random.Next(page.Height), 50, 25);
            }
        }
        else if (style == "gradient")
        {
            for (int i = 0; i < page.Height; i++)
            {
                int c = i * 255 / page.Height;
                using var pen = new Pen(Color.FromArgb(c,c,c));
                g.DrawLine(pen, 0, i, W, i);
            }
        }
        else for (int i = 0; i * 32 < page.Height; i++)
        {
            string text = style == "periodic" ? "重复行 无法判断位置" :
                $"第 {i} 行  浏览器页面 {random.Next(1_000_000)}  English text: {random.Next(50_000_000)}";
            g.DrawString(text, font, style == "dark" ? Brushes.White : Brushes.Black, 25, i * 32);
        }
    }
    Bitmap Frame(int y, int height = H)
    {
        var b = new Bitmap(W, height, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(b);
        g.DrawImageUnscaled(page, 0, head - y);
        if (head > 0) g.FillRectangle(Brushes.AliceBlue, 0, 0, W, head);
        if (foot > 0) g.FillRectangle(Brushes.Gray, 0, height - foot, W, foot);
        return b;
    }
    using var stitcher = new ScrollStitcher();
    int last = -1;
    foreach (int y in offsets)
    {
        using var b = Frame(y);
        var result = stitcher.Add(b);
        if (style is "periodic" or "gradient")
        {
            if (result == R.Appended) throw new Exception($"Ambiguous {style} was appended");
            continue;
        }
        var expected = last == -1 ? R.First : last == y ? R.Unchanged : R.Appended;
        if (result != expected || stitcher.Height != H + y)
            throw new Exception($"{style}, {last} -> {y}: expected {expected} got {result}, height {stitcher.Height}");
        last = y;
    }
    if (last != -1)
    {
        using var reverse = Frame(last - 115);
        if (stitcher.Add(reverse) != R.NoMatch) throw new Exception("Accepted reverse scroll");
        using var jump = Frame(0);
        if (stitcher.Add(jump) != R.NoMatch) throw new Exception("Accepted unrelated view");
        using var actual = stitcher.Render();
        using var expected = Frame(0, H + last);
        for (int y = 0; y < actual.Height; y++)
        for (int x = 0; x < actual.Width; x++)
            if (actual.GetPixel(x,y) != expected.GetPixel(x,y)) throw new Exception($"Pixel mismatch {style} at {x},{y}");
    }
    Console.WriteLine($"OK {style} ({stitcher.Height}px)");
}

