using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CommandAShot.Windows;

/// <summary>Manual scrolling only. Samples the opted-in rectangle while the floating bar is active.</summary>
internal static class ScrollCapture
{
    private static Bar? _bar;
    internal static bool Active => _bar is { IsDisposed: false };
    internal static void Cancel() => _bar?.Close();

    internal static void Start(Rectangle screenRect)
    {
        if (Active) return;
        try
        {
            if (screenRect.Width < 96 || screenRect.Height < 120)
                throw new InvalidOperationException("请框选至少 96 × 120 像素的区域，尽量多留几行文字。");
            if ((long)screenRect.Width * screenRect.Height > 10_000_000)
                throw new InvalidOperationException("选区太大，请缩小范围后再试。");
            if (!Screen.AllScreens.Any(s => s.Bounds.Contains(screenRect)))
                throw new InvalidOperationException("请在同一块屏幕内选择滚动区域。");

            var bar = new Bar(screenRect);
            _bar = bar;
            bar.Disposed += (_, _) => { if (_bar == bar) _bar = null; };
            bar.Show();
        }
        catch (Exception ex)
        {
            _bar?.Dispose();
            MessageBox.Show(ex.Message, "滚动截图", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private sealed class Bar : Form
    {
        private readonly Rectangle _area;
        private readonly ScrollStitcher _image = new();
        private readonly Timer _timer = new() { Interval = 300 };
        private readonly Button _pause = MakeButton("暂停");
        private readonly Button _cancel = MakeButton("取消");
        private readonly Button _save = MakeButton("保存");
        private readonly Button _copy = MakeButton("完成并复制", true);
        private readonly Font _font = new("Microsoft YaHei UI", 9f);
        private string _message = "准备截取，请稍候…";
        private bool _paused, _warning, _saving;
        private int _misses;
        private Point? _drag;
        private long _lastChange = Environment.TickCount64;
        private static readonly Color Green = Color.FromArgb(5, 154, 83);

        protected override bool ShowWithoutActivation => true;

        internal Bar(Rectangle area)
        {
            _area = area;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            Text = "滚动截图";
            BackColor = Color.White;
            Font = _font;
            Controls.AddRange(new Control[] { _cancel, _pause, _save, _copy });
            _pause.Enabled = _save.Enabled = _copy.Enabled = false;
            _pause.Click += (_, _) =>
            {
                if (!_paused) Pause("已暂停，继续前请回到上次的位置。", false);
                else
                {
                    if (Bounds.IntersectsWith(_area)) { SetMessage("先把浮窗拖出截图区域。", true); return; }
                    _paused = false;
                    _pause.Text = "暂停";
                    _lastChange = Environment.TickCount64;
                    _misses = 0;
                    SetMessage("请在选区内慢慢向下滚动", false);
                    _timer.Start();
                }
            };
            _cancel.Click += (_, _) => Close();
            _save.Click += (_, _) => Finish(saveFile: true);
            _copy.Click += (_, _) => Finish(saveFile: false);
            _timer.Tick += (_, _) => Sample();
            Location = area.Location;
            Arrange();
        }

        private static Button MakeButton(string text, bool primary = false)
        {
            var button = new Button
            {
                Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false, TabStop = true,
                BackColor = primary ? Green : Color.FromArgb(242, 244, 245),
                ForeColor = primary ? Color.White : Color.FromArgb(45, 49, 54)
            };
            button.FlatAppearance.BorderSize = 0;
            return button;
        }

        private int S(int value) => (int)Math.Round(value * DeviceDpi / 96.0);
        private void Arrange()
        {
            ClientSize = new Size(S(328), S(103));
            _cancel.SetBounds(S(12), S(62), S(55), S(30));
            _pause.SetBounds(S(74), S(62), S(55), S(30));
            _save.SetBounds(S(136), S(62), S(63), S(30));
            _copy.SetBounds(S(206), S(62), S(110), S(30));
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            Arrange();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Arrange();
            if (!TryPlace())
            {
                MessageBox.Show(this, "请在选区外留一块空白放置操作栏，或缩小选区再试。",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
                return;
            }
            _timer.Start(); // Let the fullscreen selection window finish disappearing first.
        }

        private bool TryPlace()
        {
            foreach (var screen in Screen.AllScreens.OrderByDescending(s => s.Bounds.Contains(_area)))
            {
                var r = screen.WorkingArea;
                if (r.Width < Width || r.Height < Height) continue;
                int x = Math.Clamp(_area.Right - Width, r.Left, r.Right - Width);
                int y = Math.Clamp(_area.Top, r.Top, r.Bottom - Height);
                foreach (var pt in new[] { new Point(x, _area.Bottom + S(10)), new Point(x, _area.Top - Height - S(10)),
                    new Point(_area.Right + S(10), y), new Point(_area.Left - Width - S(10), y),
                    new Point(r.Left, r.Top), new Point(r.Right - Width, r.Bottom - Height) })
                {
                    var rect = new Rectangle(pt, Size);
                    if (!r.Contains(rect) || rect.IntersectsWith(_area)) continue;
                    Location = pt;
                    if (r.Contains(Bounds) && !Bounds.IntersectsWith(_area)) return true;
                }
            }
            return false;
        }

        private void SetMessage(string text, bool warning)
        {
            _message = text;
            _warning = warning;
            Invalidate();
        }

        private void Pause(string reason, bool warning = true)
        {
            _timer.Stop();
            _paused = true;
            _pause.Text = "继续";
            _pause.Enabled = true;
            SetMessage(reason, warning);
        }

        private void Sample()
        {
            if (_paused || _saving || _drag.HasValue || IsDisposed) return;
            if (Bounds.IntersectsWith(_area)) { Pause("浮窗挡住了选区，请拖开再继续。"); return; }
            if (Environment.TickCount64 - _lastChange > 120_000) { Pause("两分钟未滚动，已暂停。"); return; }
            try
            {
                if (!Screen.AllScreens.Any(s => s.Bounds.Contains(_area)))
                {
                    Pause("屏幕布局已改变，请重新框选。");
                    return;
                }
                _timer.Interval = 140;
                // Screen pixels have no meaningful alpha channel.
                using var frame = new Bitmap(_area.Width, _area.Height, PixelFormat.Format32bppRgb);
                using (var g = Graphics.FromImage(frame))
                    g.CopyFromScreen(_area.Location, Point.Empty, _area.Size, CopyPixelOperation.SourceCopy);
                var result = _image.Add(frame);
                if (result == ScrollStitcher.Result.Limit)
                {
                    Pause("已达到长度上限，请复制或保存。");
                    _pause.Enabled = false;
                    return;
                }
                if (result == ScrollStitcher.Result.NoMatch)
                {
                    if (++_misses >= 3) Pause("无法拼接，请回滚到上个位置再继续。");
                    else SetMessage("未找到重叠部分，请往回滚一点。", true);
                    return;
                }
                if (result != ScrollStitcher.Result.Unchanged || _misses > 0)
                {
                    _misses = 0;
                    _lastChange = Environment.TickCount64;
                    _pause.Enabled = _save.Enabled = _copy.Enabled = true;
                    SetMessage("在选区内慢慢向下滚动，每次不超过半屏", false);
                }
            }
            catch (Exception)
            {
                Pause("无法读取选区，请确认画面正常后继续。");
            }
        }

        private void Finish(bool saveFile)
        {
            if (_saving || _image.Height <= 0) return;
            Sample(); // Include the last movement even if the timer hasn't fired yet.
            _timer.Stop();
            _saving = true;
            try
            {
                if (saveFile)
                {
                    using var dialog = new SaveFileDialog
                    {
                        Title = "保存长截图", Filter = "PNG 图片|*.png", DefaultExt = "png",
                        FileName = $"长截图_{DateTime.Now:yyyyMMdd_HHmmss}.png", OverwritePrompt = true
                    };
                    if (dialog.ShowDialog(this) != DialogResult.OK || IsDisposed) return;
                    using var image = _image.Render();
                    if (!SecureFile.WritePng(dialog.FileName, image))
                        MessageBox.Show(this, "图片已保存，无法限制文件访问权限。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    using var image = _image.Render();
                    using var png = new MemoryStream();
                    image.Save(png, ImageFormat.Png);
                    if (!ClipboardService.TrySet(ClipboardService.BuildImageData(image, png.ToArray())))
                    {
                        Pause("剪贴板正忙，请重试复制或保存。");
                        return;
                    }
                }
                Close();
            }
            catch (Exception) { if (!IsDisposed) Pause("操作失败，请检查存储空间后重试。"); }
            finally
            {
                _saving = false;
                if (!IsDisposed && !_paused) _timer.Start();
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            if (keyData == (Keys.Control | Keys.C)) { Finish(false); return true; }
            if (keyData == (Keys.Control | Keys.S)) { Finish(true); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            using var border = new Pen(Color.FromArgb(189, 200, 195));
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            string title = _image.Height == 0 ? Text : $"{Text}   {_area.Width} × {_image.Height} px";
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, title, Font, new Rectangle(S(10), S(5), Width - S(20), S(24)), Green, flags);
            TextRenderer.DrawText(g, _message, Font, new Rectangle(S(10), S(30), Width - S(20), S(24)),
                _warning ? Color.FromArgb(185, 77, 16) : Color.DimGray, flags);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _drag = e.Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = Cursors.SizeAll;
            if (_drag is not Point offset) return;
            var mouse = Cursor.Position;
            var screen = Screen.FromPoint(mouse).WorkingArea;
            Location = new Point(Math.Clamp(mouse.X - offset.X, screen.Left, Math.Max(screen.Left, screen.Right - Width)),
                Math.Clamp(mouse.Y - offset.Y, screen.Top, Math.Max(screen.Top, screen.Bottom - Height)));
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) _drag = null;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            _drag = null;
            Capture = false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                _image.Dispose();
                _font.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
