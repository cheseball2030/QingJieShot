using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CommandAShot.Windows;

/// <summary>Native menu interaction and accessibility, with custom painting only.</summary>
internal sealed class TrayMenu : ContextMenuStrip
{
    private readonly MenuPainter _painter = new();
    private Font? _label, _key;
    private int _dpi;

    internal TrayMenu()
    {
        ShowImageMargin = ShowCheckMargin = false;
        AutoSize = false;
        Renderer = _painter;
        AccessibleName = "Command A Shot";
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    protected override void OnOpening(CancelEventArgs e)
    {
        // The owner updates availability and checked states just before opening.
        base.OnOpening(e);
        if (e.Cancel) return;
        bool dark = false;
        try
        {
            dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { }
        var point = Cursor.Position;
        int dpi = GetDpiForMonitor(MonitorFromPoint(point, 2), 0, out uint scale, out _) == 0 && scale >= 96
            ? (int)scale : DeviceDpi;
        Prepare(dark, dpi);
    }

    internal void Prepare(bool dark, int dpi)
    {
        SuspendLayout();
        try
        {
            if (_dpi != dpi)
            {
                _dpi = dpi;
                _label?.Dispose();
                _key?.Dispose();
                _label = new Font("Microsoft YaHei UI", 13.5f * dpi / 96, FontStyle.Regular, GraphicsUnit.Pixel);
                _key = new Font("Segoe UI", 12.5f * dpi / 96, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            _painter.Update(dark, dpi, _label!, _key!);
            int D(int n) => (int)Math.Round(n * dpi / 96.0);
            int width = D(250);
            foreach (ToolStripItem item in Items)
            {
                if (item is not ToolStripMenuItem mi || !mi.Available) continue;
                int text = TextRenderer.MeasureText(mi.Text, _label).Width;
                int badge = string.IsNullOrEmpty(mi.ShortcutKeyDisplayString) ? D(38) :
                    TextRenderer.MeasureText(mi.ShortcutKeyDisplayString, _key).Width + D(14);
                width = Math.Max(width, text + badge + D(73));
            }
            int height = 0;
            foreach (ToolStripItem item in Items)
            {
                int h = D(item is ToolStripSeparator ? 11 : MenuPainter.IsAction(item.Text) ? 42 : 35);
                item.AutoSize = false;
                item.Size = new Size(width, h);
                int top = item == Items[0] ? D(5) : 0;
                int bottom = item == Items[^1] ? D(5) : 0;
                item.Margin = new Padding(0, top, 0, bottom);
                if (item.Available) height += h + top + bottom;
            }
            Size = new Size(width, height + Padding.Vertical);
            using var edge = MenuPainter.Round(new RectangleF(0, 0, Width, Height), D(13));
            Region = new Region(edge);
        }
        finally { ResumeLayout(true); }
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _label?.Dispose(); _key?.Dispose(); }
        base.Dispose(disposing);
    }

    private sealed class MenuPainter : ToolStripRenderer
    {
        private bool _dark, _hc;
        private Font _label = null!, _key = null!;
        private float _scale;
        private int D(float n) => (int)Math.Round(n * _scale);
        private Color Tone(int light, int dark) => Color.FromArgb(unchecked((int)0xFF000000) | (_dark ? dark : light));
        private Color Surface => _hc ? SystemColors.Menu : Tone(0xFCFDFE, 0x1D2025);
        private Color Ink => _hc ? SystemColors.MenuText : Tone(0x1B222D, 0xF1F3F7);
        private Color Accent => Tone(0x008857, 0x57E7AC);
        private Color Muted => Tone(0x566172, 0xB4BECC);

        internal void Update(bool dark, int dpi, Font label, Font key)
        {
            _dark = dark;
            _hc = SystemInformation.HighContrast;
            _scale = dpi / 96f;
            _label = label;
            _key = key;
        }

        internal static bool IsAction(string? name) => name is "截图" or "截图翻译" or "提取文字" or "截图提取文字";

        internal static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void Fill(Graphics g, RectangleF r, float radius, Color color)
        {
            using var rect = Round(r, radius);
            using var brush = new SolidBrush(color);
            g.FillPath(brush, rect);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Surface);
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var edge = Round(new RectangleF(.5f, .5f, e.ToolStrip.Width - 1.5f, e.ToolStrip.Height - 1.5f), D(13));
            using var pen = new Pen(_hc ? Ink : Tone(0xD9DFE6, 0x41464E));
            g.DrawPath(pen, edge);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(_hc ? Ink : Tone(0xE5E9EF, 0x353A40));
            e.Graphics.DrawLine(pen, D(13), e.Item.Height / 2, e.Item.Width - D(13), e.Item.Height / 2);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item is not ToolStripMenuItem item || _scale == 0) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = item.Width, h = item.Height, cy = h / 2;
            string name = item.Text ?? "";
            bool selected = item.Selected && item.Enabled;
            bool action = IsAction(name);
            bool danger = name == "退出";
            Color red = Tone(0xC03447, 0xFF919F);
            Color text = !item.Enabled ? SystemColors.GrayText : _hc && selected ? SystemColors.HighlightText : danger && selected ? red : Ink;
            Color icon = name switch
            {
                "截图" => Accent,
                "截图翻译" => Tone(0x6150D9, 0xBBA5FF),
                "提取文字" or "截图提取文字" => Tone(0x216CC7, 0x77BCFF),
                _ => danger && selected ? red : Muted
            };
            if (_hc || !item.Enabled) icon = text;
            if (selected)
            {
                var hover = _hc ? SystemColors.Highlight : danger ? Tone(0xFFEAED, 0x462730) : Tone(0xEAF0F6, 0x313740);
                Fill(g, new Rectangle(D(6), D(1), w - D(12), h - D(2)), D(8), hover);
            }
            if (action && !_hc)
                Fill(g, new Rectangle(D(13), cy - D(14), D(28), D(28)), D(8), Color.FromArgb(_dark ? 32 : 24, icon));
            var save = g.Save();
            g.TranslateTransform(D(27), cy);
            g.ScaleTransform(_scale, _scale);
            Icon(g, name, icon);
            g.Restore(save);

            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine
                | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsTranslateTransform;
            int right = w - D(19);
            string? hotkey = item.ShortcutKeyDisplayString;
            if (!string.IsNullOrEmpty(hotkey))
            {
                int width = TextRenderer.MeasureText(hotkey, _key).Width + D(5);
                Rectangle badge = new(right - width, cy - D(10), width, D(20));
                if (!_hc) Fill(g, badge, D(5), selected ? Surface : Tone(0xEEF1F5, 0x30343B));
                TextRenderer.DrawText(g, hotkey, _key, badge, _hc ? text : Muted, flags | TextFormatFlags.HorizontalCenter);
                right = badge.Left - D(6);
            }
            else if (name is "暂停快捷键" or "开机自启")
            {
                Color track = _hc ? text : item.Checked ? Accent : Tone(0xB4BDCA, 0x626C78);
                Fill(g, new Rectangle(right-D(29), cy-D(8), D(29), D(16)), D(8), track);
                using var thumb = new SolidBrush(_hc ? (selected ? SystemColors.Highlight : Surface) : item.Checked && _dark ? Surface : Color.White);
                g.FillEllipse(thumb, right - D(item.Checked ? 14 : 27), cy - D(6), D(12), D(12));
                right -= D(35);
            }
            else if (item.Checked)
            {
                using var check = Stroke(_hc ? text : Accent, 1.9f * _scale);
                g.DrawLines(check, new Point[]{new(right-D(13),cy),new(right-D(9),cy+D(4)),new(right-D(1),cy-D(4))});
                right -= D(22);
            }
            TextRenderer.DrawText(g, name, _label, new Rectangle(D(50), 0, right-D(50), h), text, flags);
        }

        private static Pen Stroke(Color c, float width) => new(c, width)
        {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
        };

        private static void Icon(Graphics g, string name, Color color)
        {
            using var p = Stroke(color, 1.55f);
            void Line(float x, float y, float u, float v) => g.DrawLine(p, x, y, u, v);
            void Box(int x, int y, int width, int height)
            {
                using var path = Round(new Rectangle(x,y,width,height), 2);
                g.DrawPath(p,path);
            }
            switch (name)
            {
                case "截图":
                case "提取文字":
                case "截图提取文字":
                    foreach (int x in new[]{ -1, 1 })
                    foreach (int y in new[]{ -1, 1 })
                    {
                        Line(4*x,7*y,7*x,7*y);
                        Line(7*x,7*y,7*x,4*y);
                    }
                    if (name == "截图") { Line(-3,0,3,0); Line(0,-3,0,3); }
                    else { Line(-3,-3,3,-3); Line(0,-3,0,3); Line(-2,3,2,3); }
                    break;
                case "截图翻译":
                    Line(-3,-8,-3,-6); Line(-8,-5,2,-5);
                    g.DrawBezier(p,0,-5,-1,0,-4,3,-8,4);
                    g.DrawBezier(p,-6,-3,-6,-2,-4,1,-2,2);
                    Line(0,7,4,-2); Line(4,-2,8,7); Line(2,4,6,4);
                    break;
                case "取消滚动长截图": Box(-6,-8,12,16); Line(-2,-2,2,2);Line(-2,2,2,-2);break;
                case "关闭所有贴图": Box(-5,-7,12,12); Line(-8,-4,-8,8); Line(-8,8,4,8); break;
                case "暂停快捷键": g.DrawEllipse(p,-7,-7,14,14); Line(-2,-2,-2,2);Line(2,-2,2,2);break;
                case "开机自启": g.DrawArc(p,-7,-7,14,14,-55,290); Line(0,-8,0,0);break;
                case "设置…": case "设置":
                    Line(-7,-4,-5,-4); Line(-1,-4,7,-4); g.DrawEllipse(p,-5,-6,4,4);
                    Line(-7,4,1,4); Line(5,4,7,4); g.DrawEllipse(p,1,2,4,4);break;
                case "清空剪贴板":
                    Box(-6,-6,12,14); Box(-3,-8,6,4); Line(-2,0,2,4); Line(2,0,-2,4); break;
                case "快捷键说明":
                    Box(-8,-5,16,11);
                    for(int x=-5;x<=5;x+=3) Line(x,-2,x+.4f,-2);
                    Line(-4,2,4,2);break;
                case "退出":
                    Line(0,-7,-6,-7);Line(-6,-7,-6,7);Line(-6,7,0,7);
                    Line(-1,0,8,0);Line(4,-4,8,0);Line(8,0,4,4);break;
                default:
                    using (var cloud = new GraphicsPath())
                    {
                        cloud.AddBezier(-4,5,-9,5,-9,-1,-6,-2);
                        cloud.AddBezier(-6,-2,-5,-9,4,-7,4,-2);
                        cloud.AddBezier(4,-2,9,-2,9,5,5,5);
                        cloud.CloseFigure();
                        g.DrawPath(p,cloud);
                    }
                    break;
            }
        }
    }
}

