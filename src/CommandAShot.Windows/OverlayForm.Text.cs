using System;
using System.Drawing;
using System.Windows.Forms;
using CommandAShot.Core;

namespace CommandAShot.Windows;

public sealed partial class OverlayForm
{
	private TextBox? _editor;
	private Font? _editFont;
	private Mark? _editingMark;
	private Point _textOrigin;
	private float TextPixels => (12 + _width * 2.5f) * DeviceDpi / 96f;

	private void StartText(Point point)
	{
		var selection = Rectangle.Round(_document.Selection);
		// Find the topmost existing label. The editor replaces it only after confirmation.
		using var graphics = Graphics.FromImage(_screenImage);
		_editingMark = _document.Marks.FindLast(mark =>
		{
			if (mark.Tool != DrawingTool.Text || mark.Points.Count == 0) return false;
			using Font font = AnnotationRenderer.CreateTextFont(mark.TextSize);
			SizeF size = graphics.MeasureString(mark.Text, font, (int)Math.Ceiling(mark.TextWidth));
			return new RectangleF(mark.Points[0], size).Contains(point);
		});
		float pixels = _editingMark?.TextSize ?? TextPixels;
		_textOrigin = _editingMark != null ? Point.Round(_editingMark.Points[0]) : new Point(
			Math.Clamp(point.X, selection.Left, Math.Max(selection.Left, selection.Right - (int)(pixels * 2))),
			Math.Clamp(point.Y, selection.Top, Math.Max(selection.Top, selection.Bottom - (int)(pixels * 1.6))));
		_editor = new TextBox
		{
			AccessibleName = "截图文字标注",
			BorderStyle = BorderStyle.FixedSingle,
			Multiline = true,
			WordWrap = true,
			AcceptsReturn = true,
			MaxLength = 4096,
			Text = _editingMark?.Text ?? string.Empty
		};
		_editor.TextChanged += (_, _) => SizeEditor();
		_editor.KeyDown += (_, e) =>
		{
			if (e.KeyCode == Keys.Enter && !e.Shift)
			{
				e.SuppressKeyPress = true;
				FinishText();
			}
		};
		Controls.Add(_editor);
		ApplyTextStyle(_editingMark?.Color ?? _color, pixels);
		_editor.SelectAll();
	}

	private void ApplyTextStyle(Color color, float pixels)
	{
		if (_editor == null) return;
		// WinForms keeps the original Font instance on an equivalent assignment.
		// Changing only the color must leave that live instance intact.
		pixels = Math.Clamp(pixels, 10f, 144f);
		if (_editFont == null || Math.Abs(_editFont.Size - pixels) > 0.01f)
		{
			var previous = _editFont;
			_editor.Font = _editFont = AnnotationRenderer.CreateTextFont(pixels);
			previous?.Dispose();
		}
		_editor.BackColor = color.GetBrightness() >= 0.55f ? Color.FromArgb(35, 39, 43) : Color.White;
		_editor.ForeColor = color;
		_toolbar.SetColor(color);
		SizeEditor();
		_editor.BringToFront();
		_editor.Focus();
		Invalidate();
	}

	private void SizeEditor()
	{
		if (_editor == null) return;
		int available = Math.Max(1, (int)_document.Selection.Right - _textOrigin.X);
		int maxWidth = Math.Max(1, Math.Min(ClientSize.Width, Math.Max(available, 120)));
		using Graphics graphics = Graphics.FromImage(_screenImage);
		var size = graphics.MeasureString(_editor.Text + " ", _editor.Font, available);
		int width = Math.Min(maxWidth, Math.Max(120, (int)Math.Ceiling(size.Width) + 16));
		int height = Math.Min(ClientSize.Height, (int)Math.Ceiling(size.Height) + 12);
		_editor.Bounds = new Rectangle(
			Math.Clamp(_textOrigin.X, 0, Math.Max(0, ClientSize.Width - width)),
			Math.Clamp(_textOrigin.Y, 0, Math.Max(0, ClientSize.Height - height)), width, height);
	}

	private bool HandleTextKey(Keys keyData)
	{
		switch (keyData)
		{
		case Keys.Escape: FinishText(cancel: true); break;
		case Keys.Enter: FinishText(); break;
		case Keys.Control | Keys.S: SaveAndClose(); break;
		case Keys.F3: PinSelection(); break;
		default: return false; // Preserve native IME, selection, copy/paste and undo.
		}
		return true;
	}

	private void FinishText(bool cancel = false)
	{
		if (_editor == null) return;
		var editor = _editor;
		var existing = _editingMark;
		_editor = null;
		_editingMark = null;
		if (!cancel)
		{
			string text = editor.Text.TrimEnd();
			if (existing != null || text.Length > 0)
			{
				if (existing == null || text != existing.Text || editor.ForeColor != existing.Color || editor.Font.Size != existing.TextSize)
				{
					_history.Push(_document.Snapshot());
					if (existing != null && text.Length == 0) _document.Marks.Remove(existing);
					else
					{
						var mark = existing ?? new Mark { Tool = DrawingTool.Text, Points = { _textOrigin } };
						mark.Color = editor.ForeColor;
						mark.Text = text;
						mark.TextSize = editor.Font.Size;
						mark.TextWidth = Math.Max(1, _document.Selection.Right - _textOrigin.X);
						if (existing == null) _document.Marks.Add(mark);
					}
					UpdateHistory();
				}
			}
		}
		editor.Dispose();
		_editFont?.Dispose();
		_editFont = null;
		_toolbar.SetColor(_color);
		if (!_finished) Focus();
		Invalidate();
	}

	private void DrawTextHint(Graphics graphics)
	{
		string hint = _editor == null ? "点击添加或修改文字" : "Enter 确认   ·   Shift+Enter 换行   ·   Esc 放弃修改";
		float y = _toolbar.Bottom + 6;
		if (y + 42 > ClientSize.Height) y = _toolbar.Top - 44;
		DrawBubble(graphics, hint, _toolbar.Left, y);
	}
}
