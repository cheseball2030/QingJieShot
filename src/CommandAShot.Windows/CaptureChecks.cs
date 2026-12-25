using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using CommandAShot.Core;

namespace CommandAShot.Windows;

public sealed partial class OverlayForm
{
    internal static string CheckCaptureAssist(string? preview = null)
    {
        using Bitmap source = UiPreview.CreateSynthetic(1320,840);
        var screen = Screen.PrimaryScreen ?? throw new InvalidOperationException("没有可用的显示器");
        using var overlay = new OverlayForm(source, screen, new AppSettings(), _=>{}, _=>{});
        overlay.Bounds = new Rectangle(Point.Empty, source.Size);
        Rectangle candidate = new(270,80,1030,650);
        overlay._windowRects.Add(candidate);
        overlay._windowRects.Add(overlay.ClientRectangle);
        using var canvas = new Bitmap(source.Width,source.Height, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(canvas);
        foreach (var point in new Point[] { new(0,0), new(1319,0), new(0,839), new(1319,839), new(876,470) })
        {
            overlay.UpdateCaptureAssist(point);
            var lens = overlay._lens;
            if (!overlay.ClientRectangle.Contains(lens) || lens.Contains(point))
                throw new InvalidOperationException("放大镜超出边界或遮住鼠标");
            overlay.RenderTo(g);
        }
        if (preview != null) canvas.Save(preview, ImageFormat.Png);
        if (overlay._candidate != candidate || !overlay.HandleCaptureKey(Keys.Enter)
            || overlay.Document.PixelRect != candidate) throw new InvalidOperationException("窗口选择错误");
        if (Hex(source.GetPixel(0,0)).Length != 7) throw new InvalidOperationException("颜色格式错误");
        overlay.HandleCaptureKey(Keys.Shift | Keys.Left);
        if (overlay.Document.PixelRect.X != candidate.X - 10) throw new InvalidOperationException("微调选区错误");
        overlay.Undo();
        if (overlay.Document.PixelRect != candidate) throw new InvalidOperationException("撤销移动失败");
        overlay.HandleCaptureKey(Keys.Control | Keys.A);
        if (overlay.Document.PixelRect != overlay.ClientRectangle) throw new InvalidOperationException("全选范围错误");
        overlay.Document.Marks.Add(new Mark
        {
            Tool=DrawingTool.Cover, Color=Color.Black, Points={new PointF(400,250),new PointF(800,370)}
        });
        using var redacted = overlay.RenderOcrImage();
        if (redacted.GetPixel(420,300).ToArgb() != Color.Black.ToArgb())
            throw new InvalidOperationException("OCR 输入没有包含遮盖");
        if (overlay._ocr != null) throw new InvalidOperationException("普通截图不应提前创建 OCR 面板");
        return "lens corners, window selection, nudge, undo, full screen, redaction";
    }
}
