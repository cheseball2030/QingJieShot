using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CommandAShot.Core;

namespace CommandAShot.Windows;

internal enum CaptureAction { Image, Read, Translate }

public sealed partial class OverlayForm
{
    private readonly List<Rectangle> _windowRects = new();
    private Point _samplePoint;
    private Rectangle _candidate, _lens;
    private bool _assistVisible;
    internal CaptureAction ActionAfterSelection { get; set; }
    internal bool QuickOcr => ActionAfterSelection != CaptureAction.Image;
    internal bool QuickTranslate => ActionAfterSelection == CaptureAction.Translate;

    // Keep only the geometry of the last used region, never the image or its marks.
    private static (string Device, Rectangle Screen, Rectangle Region)? _recent;

    private void RememberRegion()
    {
        if (HasSelection) _recent = (_screen.DeviceName, _screen.Bounds, _document.PixelRect);
    }

    private Rectangle RecentRegion => _recent is { } last && last.Device == _screen.DeviceName
        && last.Screen == _screen.Bounds && new Rectangle(Point.Empty, _screenImage.Size).Contains(last.Region)
        ? last.Region : Rectangle.Empty;

    private void SelectionReady()
    {
        UpdateToolbar();
        UpdateHistory();
        Invalidate();
        if (QuickOcr && HasSelection) StartReading(QuickTranslate);
    }

    // Snapshot visible frame bounds only, before showing the overlay. The screen
    // bitmap and window geometry then stay in the same physical coordinate system.
    internal void ReadWindowBounds()
    {
        Rectangle screen = _screen.Bounds;
        _windowRects.Clear();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            if (DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            if (DwmGetWindowAttribute(hwnd, 9, out Frame frame, 16) != 0 && !GetWindowRect(hwnd, out frame))
                return true;
            Rectangle rect = Rectangle.Intersect(screen, Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom));
            if (rect.Width < 40 || rect.Height < 28) return true;
            rect.Offset(-screen.X, -screen.Y);
            _windowRects.Add(rect);
            return true;
        }, IntPtr.Zero);
    }

    private RectangleF GetClickSelection(PointF point)
    {
        foreach (Rectangle rect in _windowRects)
            if (rect.Contains(Point.Round(point))) return rect;
        return new Rectangle(Point.Empty, _screenImage.Size);
    }

    private void UpdateCaptureAssist(Point point)
    {
        int w = _screenImage.Width, h = _screenImage.Height;
        _samplePoint = new Point(Math.Clamp(point.X, 0, w-1), Math.Clamp(point.Y, 0, h-1));
        Rectangle old = _lens, oldCandidate = _candidate;
        _candidate = _dragMode == DragMode.None ? Rectangle.Round(GetClickSelection(point)) : Rectangle.Empty;
        float dpi = DeviceDpi / 96f;
        int width = (int)(186*dpi), height = (int)(130*dpi), offset = (int)(22*dpi);
        int x = point.X + offset, y = point.Y + offset;
        if (x + width > w - 4) x = point.X - width - offset;
        if (y + height > h - 4) y = point.Y - height - offset;
        _lens = new Rectangle(Math.Max(4,x), Math.Max(4,y), width, height);
        _assistVisible = true;
        if (oldCandidate != _candidate || (old.Top < 90) != (_lens.Top < 90)) Invalidate();
        else
        {
            Invalidate(Rectangle.Inflate(old,2,2));
            Invalidate(Rectangle.Inflate(_lens,2,2));
        }
    }

    private void PaintCaptureAssist(Graphics g)
    {
        if (!_assistVisible) return;
        if (!_candidate.IsEmpty && _dragMode == DragMode.None)
        {
            g.DrawImage(_screenImage, _candidate, _candidate, GraphicsUnit.Pixel);
            using var border = new Pen(Color.FromArgb(7,193,96), 2);
            g.DrawRectangle(border, _candidate.X + 1, _candidate.Y + 1, _candidate.Width - 2, _candidate.Height - 2);
            string tip = ActionAfterSelection switch
            {
                CaptureAction.Translate => (_settings.EffectiveProvider == "local" ? "中英离线翻译" : "在线翻译文字") + "     拖动框选或单击窗口     F 取消翻译",
                CaptureAction.Read => "拖动框选或单击窗口，松开后提取文字     T 取消识字",
                _ => $"单击选窗口  {_candidate.Width} × {_candidate.Height}     拖动框选     T 提取文字     F 翻译     Ctrl+A 全屏"
            };
            if (!RecentRegion.IsEmpty) tip += "     R 上次选区";
            tip += "     Esc 退出";
            using var font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            float left = (ClientSize.Width - g.MeasureString(tip, font).Width - 20) / 2f;
            DrawBubble(g, tip, left, _lens.Top < 90 ? ClientSize.Height - 70 : 28);
        }
        float dpi = DeviceDpi / 96f;
        int cell = Math.Max(5,(int)(7*dpi)), cx = _lens.Left + _lens.Width / 2;
        int cy = _lens.Top + cell*5 + cell/2 + 1;
        int x = _samplePoint.X, y = _samplePoint.Y;
        Color color = _screenImage.GetPixel(x,y);
        var saved = g.Save();
        using var outline = RoundRect(_lens, 8*dpi);
        g.SetClip(outline, CombineMode.Intersect);
        using var fill = new SolidBrush(Color.FromArgb(30,32,34));
        g.FillRectangle(fill, _lens);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_screenImage, new Rectangle(cx-14*cell-cell/2,cy-5*cell-cell/2,29*cell,11*cell),
                    new Rectangle(x-14,y-5,29,11), GraphicsUnit.Pixel);
        int side = cell/2;
        using var cross = new SolidBrush(Color.FromArgb(90,7,193,96));
        g.FillRectangle(cross, _lens.Left, cy-side, _lens.Width, cell);
        g.FillRectangle(cross, cx-side, _lens.Top, cell, 11*cell);
        g.DrawRectangle(Pens.Black, cx-side-1, cy-side-1, cell+2,cell+2);
        g.DrawRectangle(Pens.White, cx-side, cy-side, cell,cell);
        using var swatch = new SolidBrush(color);
        float labelY = _lens.Bottom - 44*dpi;
        g.FillRectangle(swatch,_lens.Left+11*dpi,labelY+2*dpi,13*dpi,13*dpi);
        g.DrawRectangle(Pens.Gray,_lens.Left+11*dpi,labelY+2*dpi,13*dpi,13*dpi);
        using var font2 = new Font("Microsoft YaHei UI", 12f*dpi, FontStyle.Regular, GraphicsUnit.Pixel);
        g.DrawString($"{Hex(color)}    C 复制颜色", font2,Brushes.White,_lens.Left+29*dpi,labelY);
        g.DrawString($"X {x + _screen.Bounds.X}    Y {y + _screen.Bounds.Y}",font2,Brushes.LightGray,_lens.Left+9*dpi,labelY+20*dpi);
        g.Restore(saved);
        using var pen = new Pen(Color.FromArgb(180,255,255,255));
        g.DrawPath(pen,outline);
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private bool HandleCaptureKey(Keys key)
    {
        if (_dragMode != DragMode.None || _saveDialogOpen || _copying) return false;
        if (!HasSelection && key is Keys.T or Keys.F4 or Keys.F)
        {
            var requested = key == Keys.F ? CaptureAction.Translate : CaptureAction.Read;
            ActionAfterSelection = ActionAfterSelection == requested ? CaptureAction.Image : requested;
            Invalidate();
            return true;
        }
        if (HasSelection && key == Keys.F)
        {
            RequestTranslation();
            return true;
        }
        if (HasSelection && (key == Keys.L || key == (Keys.Control | Keys.L)))
        {
            BeginScrollCapture();
            return true;
        }
        if (!HasSelection && key == Keys.C && _assistVisible)
        {
            if (ClipboardService.TrySetText(Hex(_screenImage.GetPixel(_samplePoint.X,_samplePoint.Y))))
                Finish(true);
            else System.Media.SystemSounds.Beep.Play();
            return true;
        }
        if (key == (Keys.Control | Keys.A) || (!HasSelection && key == Keys.Enter && !_candidate.IsEmpty)
            || (!HasSelection && key == Keys.R && !RecentRegion.IsEmpty))
        {
            if (HasSelection) _history.Push(_document.Snapshot());
            _document.Selection = key switch
            {
                Keys.Enter => _candidate,
                Keys.R => RecentRegion,
                _ => new Rectangle(Point.Empty, _screenImage.Size)
            };
            _selected = true;
            SetTool(DrawingTool.Move);
            SelectionReady();
            return true;
        }

        if (!HasSelection || (key & (Keys.Control | Keys.Alt)) != 0) return false;
        int step = (key & Keys.Shift) != 0 ? 10 : 1;
        var delta = (key & Keys.KeyCode) switch
        {
            Keys.Up => new SizeF(0,-step), Keys.Down => new SizeF(0,step),
            Keys.Left => new SizeF(-step,0), Keys.Right => new SizeF(step,0),
            _ => SizeF.Empty
        };
        if (delta.IsEmpty) return false;
        var old = _document.Snapshot();
        _document.MoveSelection(delta, ClientRectangle);
        if (old.Selection != _document.Selection)
        {
            _history.Push(old);
            UpdateHistory();
            UpdateToolbar();
            Invalidate();
        }
        return true;
    }

    internal Bitmap RenderOcrImage() => _document.Marks.Count == 0
        ? CaptureService.Crop(_screenImage, _document.PixelRect)
        : AnnotationRenderer.RenderSelection(_screenImage, _document, MosaicImage);

    private void BeginScrollCapture()
    {
        if (!HasSelection || _dragMode != DragMode.None || _copying) return;
        FinishText();
        if (_document.Marks.Count > 0)
        {
            MessageBox.Show(this,"长截图会重新读取屏幕。请先撤销选区内的标注和打码，再开始滚动。","滚动长截图");
            return;
        }
        Rectangle region = GetSelectionScreenRect();
        if (region.Height < 120 || region.Width < 96)
        {
            MessageBox.Show(this,"请框选更大的滚动区域，至少 96 × 120 像素。","滚动长截图");
            return;
        }
        Finish(true);
        ScrollCapture.Start(region);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Frame { public int Left, Top, Right, Bottom; }
    private delegate bool EnumProc(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Frame frame);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out Frame frame, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
}

