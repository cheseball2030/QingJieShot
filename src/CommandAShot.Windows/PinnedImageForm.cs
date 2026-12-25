using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace CommandAShot.Windows;

public sealed partial class OverlayForm
{
	private void PinSelection()
	{
		if (!HasSelection || _copying || _dragMode != DragMode.None || _finished) return;
		FinishText();
		Bitmap? image = null;
		PinnedImageForm? pin = null;
		try
		{
			image = AnnotationRenderer.RenderSelection(_screenImage, _document, MosaicImage);
			pin = new PinnedImageForm(image, GetSelectionScreenRect().Location);
			image = null; // The pin now owns its copy, independent of the capture and clipboard.
			pin.Show();
		}
		catch (Exception ex)
		{
			pin?.Dispose();
			image?.Dispose();
			MessageBox.Show(this, "贴图失败：" + ex.Message, "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			return;
		}
		Finish(success: true);
	}
}

internal sealed class PinnedImageForm : Form
{
	private readonly Bitmap _image;
	private readonly ContextMenuStrip _menu = new();
	private Point? _dragOrigin;
	private double _scale = 1;
	private double? _beforeThumbnail;

	internal PinnedImageForm(Bitmap image, Point location)
	{
		_image = image;
		Text = "贴图";
		FormBorderStyle = FormBorderStyle.None;
		StartPosition = FormStartPosition.Manual;
		ShowInTaskbar = false;
		TopMost = true;
		AutoScaleMode = AutoScaleMode.None;
		DoubleBuffered = true;
		ResizeRedraw = true;
		Cursor = Cursors.SizeAll;
		Bounds = new Rectangle(location, image.Size);
		var workArea = Screen.FromRectangle(Bounds).WorkingArea;
		// A full-screen pin would otherwise block access to the desktop.
		double fit = Math.Min(workArea.Width / (double)image.Width, workArea.Height / (double)image.Height);
		if (fit < 1.10) Zoom(fit * 0.8, new Point(Width / 2, Height / 2));
		_menu.Items.Add("复制原图    Ctrl+C", null, (_, _) => CopyImage());
		_menu.Items.Add("另存为…     Ctrl+S", null, (_, _) => SaveImage());
		var restore = _menu.Items.Add("原始大小    1", null, (_, _) => ResetZoom());
		var thumbnail = _menu.Items.Add("缩略图", null, (_, _) => ToggleThumbnail());
		_menu.Opening += (_, _) => thumbnail.Text = (_beforeThumbnail == null ? "缩成小图" : "恢复大小") + "    Shift+双击";
		_menu.Opening += (_, _) => restore.Text = $"原始大小    1  （当前 {_scale:P0}）";
		_menu.Items.Add(new ToolStripSeparator());
		_menu.Items.Add("关闭贴图    双击 / Esc", null, (_, _) => Close());
		ContextMenuStrip = _menu;
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		if (ClientSize == _image.Size)
			e.Graphics.DrawImageUnscaled(_image, Point.Empty);
		else
		{
			e.Graphics.InterpolationMode = _scale < 1 ? InterpolationMode.HighQualityBilinear : InterpolationMode.NearestNeighbor;
			e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
			e.Graphics.DrawImage(_image, ClientRectangle, 0, 0, _image.Width, _image.Height, GraphicsUnit.Pixel);
		}
		if (ClientRectangle.Contains(PointToClient(Cursor.Position)))
		{
			using var pen = new Pen(Color.FromArgb(6, 173, 86));
			e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
		}
	}

	protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
	protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }

	protected override void OnMouseDown(MouseEventArgs e)
	{
		base.OnMouseDown(e);
		if (e.Button != MouseButtons.Left) return;
		if (e.Clicks > 1)
		{
			if ((ModifierKeys & Keys.Shift) != 0) ToggleThumbnail();
			else Close();
			return;
		}
		_dragOrigin = e.Location;
		Capture = true;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (_dragOrigin is Point anchor && Capture && e.Button == MouseButtons.Left)
			Location = new Point(Left + e.X - anchor.X, Top + e.Y - anchor.Y);
	}

	protected override void OnMouseCaptureChanged(EventArgs e)
	{
		base.OnMouseCaptureChanged(e);
		if (!Capture) _dragOrigin = null;
	}

	protected override void OnMouseWheel(MouseEventArgs e)
	{
		base.OnMouseWheel(e);
		if (_dragOrigin == null) Zoom(_scale * Math.Pow(1.15, e.Delta / 120d), e.Location);
	}

	private void ResetZoom() => Zoom(1d, new Point(Width / 2, Height / 2));

	private void ToggleThumbnail()
	{
		double? restore = _beforeThumbnail;
		double old = _scale;
		double target = Math.Min(old * 0.5, 180d * DeviceDpi / 96 / Math.Max(_image.Width, _image.Height));
		Zoom(restore ?? target, new Point(Width / 2, Height / 2));
		if (restore == null) _beforeThumbnail = old;
	}

	private void Zoom(double scale, Point anchor)
	{
		_beforeThumbnail = null;
		// Keep the same source pixel under the pointer, including on left-side monitors.
		int longest = Math.Max(_image.Width, _image.Height);
		_scale = Math.Clamp(scale, Math.Min(1d, Math.Max(0.05d, 32d / longest)), Math.Max(1d, Math.Min(8d, 10000d / longest)));
		int w = Math.Max(1, (int)Math.Round(_image.Width * _scale));
		int h = Math.Max(1, (int)Math.Round(_image.Height * _scale));
		Bounds = new Rectangle(
			Left + anchor.X - (int)Math.Round(anchor.X * w / (double)Width),
			Top + anchor.Y - (int)Math.Round(anchor.Y * h / (double)Height), w, h);
	}

	protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
	{
		if ((keyData & (Keys.Alt | Keys.Control)) == 0)
		{
			int step = (keyData & Keys.Shift) == 0 ? 1 : 10;
			switch (keyData & Keys.KeyCode)
			{
			case Keys.Left: Left -= step; return true;
			case Keys.Right: Left += step; return true;
			case Keys.Up: Top -= step; return true;
			case Keys.Down: Top += step; return true;
			}
		}
		switch (keyData)
		{
		case Keys.Escape: Close(); break;
		case Keys.Control | Keys.C: CopyImage(); break;
		case Keys.Control | Keys.S: SaveImage(); break;
		case Keys.D1:
		case Keys.NumPad1: ResetZoom(); break;
		default: return base.ProcessCmdKey(ref msg, keyData);
		}
		return true;
	}

	private void CopyImage()
	{
		try
		{
			using var stream = new MemoryStream();
			_image.Save(stream, ImageFormat.Png);
			if (!ClipboardService.TrySet(ClipboardService.BuildImageData(_image, stream.ToArray())))
				ShowWarning("剪贴板正忙，请稍后按 Ctrl+C 重试。");
		}
		catch (Exception ex) { ShowWarning("复制失败：" + ex.Message); }
	}

	private void SaveImage()
	{
		using var dialog = new SaveFileDialog
		{
			Filter = "PNG 图片 (*.png)|*.png",
			FileName = $"贴图 {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png",
			RestoreDirectory = true
		};
		try
		{
			if (dialog.ShowDialog(this) == DialogResult.OK && !SecureFile.WritePng(dialog.FileName, _image))
				ShowWarning("已保存。当前文件夹不支持收紧权限，请确认此位置可信。");
		}
		catch (Exception ex) { ShowWarning("保存失败：" + ex.Message); }
	}

	private void ShowWarning(string message) => MessageBox.Show(this, message, "贴图", MessageBoxButtons.OK, MessageBoxIcon.Warning);

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			_menu.Dispose();
			_image.Dispose();
		}
		base.Dispose(disposing);
	}
}
