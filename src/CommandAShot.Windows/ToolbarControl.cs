using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using CommandAShot.Core;

namespace CommandAShot.Windows;

public sealed class ToolbarControl : Panel
{
	public static readonly Color[] Palette =
	{
		Color.FromArgb(255, 64, 69), Color.FromArgb(255, 179, 31), Color.FromArgb(59, 217, 117),
		Color.FromArgb(54, 158, 255), Color.FromArgb(191, 110, 255), Color.White, Color.Black
	};

	private static readonly Color Accent = Color.FromArgb(6, 173, 86);
	private static readonly Color Ink = Color.FromArgb(50, 56, 62);
	private static readonly Color Line = Color.FromArgb(223, 226, 230);
	private static readonly float[] Weights = { 2f, 4f, 6f, 8f, 12f, 18f };

	private const int BarHeight = 48;
	private const int ButtonWidth = 36;
	private const int PaddingX = 8;
	private const int SeparatorWidth = 10;
	private int _nextX = PaddingX;
	private int BarWidth => _nextX + PaddingX;
	// Keep the drawing tools together above the actions on narrow screens.
	private readonly int _actionOffset;
	private int CompactWidth => BarWidth - _actionOffset;
	private bool TwoRows => _actionOffset > 0 && Height * BarWidth > 2 * Width * BarHeight;

	private readonly List<(IconButton Button, int X, int Width)> _buttons = new();
	private readonly List<int> _separators = new();
	private readonly Dictionary<DrawingTool, IconButton> _tools = new();
	private readonly IconButton _style;
	private readonly IconButton _undo;
	private readonly IconButton _redo;
	private readonly ToolTip _tips = new() { AutoPopDelay = 6000, InitialDelay = 240, ReshowDelay = 80, ShowAlways = true };
	private ToolStripDropDown? _styleMenu;
	private float _width = 4f;

	public event Action<DrawingTool>? ToolSelected;
	public event Action<Color, int>? ColorChanged;
	public event Action<float>? WidthChanged;
	public event Action? UndoRequested;
	public event Action? RedoRequested;
	public event Action? ReselectRequested;
	public event Action? SaveRequested;
	public event Action? CancelRequested;
	public event Action? CompleteRequested;
	public event Action? OcrRequested;
	public event Action? TranslateRequested;
	public event Action? PinRequested;
	public event Action? ScrollRequested;

	public ToolbarControl()
	{
		DoubleBuffered = true;
		BackColor = Color.White;
		SetStyle(ControlStyles.ResizeRedraw, true);
		SuspendLayout();
		AddTool(DrawingTool.Move, Glyph.Move, "移动或缩放选区  V · 双击复制");
		AddTool(DrawingTool.Rectangle, Glyph.Rectangle, "矩形  R · 按住 Shift 画正方形");
		AddTool(DrawingTool.Ellipse, Glyph.Ellipse, "椭圆  O · 按住 Shift 画正圆");
		AddTool(DrawingTool.Arrow, Glyph.Arrow, "箭头  A · 按住 Shift 对齐角度");
		AddTool(DrawingTool.Pen, Glyph.Pen, "画笔  P");
		AddTool(DrawingTool.Text, Glyph.Text, "添加文字  W · 点击已有文字可修改");
		AddTool(DrawingTool.Mosaic, Glyph.Mosaic, "马赛克  M · 涂抹打码");
		AddTool(DrawingTool.Cover, Glyph.Cover, "实色遮盖  B · 拖动遮住敏感信息");
		_style = AddButton(Glyph.Style, "颜色、线宽与字号", ShowStyleMenu);
		AddSeparator();
		_actionOffset = _nextX - PaddingX;
		AddButton(Glyph.Ocr, "提取文字  T · 选字、编辑或复制", () => OcrRequested?.Invoke(), 90);
		AddButton(Glyph.Translate, "翻译  F · 自动识别并翻译选区文字", () => TranslateRequested?.Invoke(), 66)
			.ForeColor = Color.FromArgb(4, 128, 70);
		AddButton(Glyph.Pin, "贴到桌面  F3 · 滚轮缩放，双击关闭", () => PinRequested?.Invoke());
		AddButton(Glyph.Scroll, "滚动长截图 (L)", () => ScrollRequested?.Invoke());
		AddSeparator();
		_undo = AddButton(Glyph.Undo, "撤销  Ctrl+Z", () => UndoRequested?.Invoke());
		_redo = AddButton(Glyph.Redo, "重做  Ctrl+Shift+Z", () => RedoRequested?.Invoke());
		AddButton(Glyph.Reselect, "重新框选", () => ReselectRequested?.Invoke());
		AddButton(Glyph.Save, "保存图片  Ctrl+S", () => SaveRequested?.Invoke());
		AddSeparator();
		AddButton(Glyph.Cancel, "取消  Esc", () => CancelRequested?.Invoke()).ForeColor = Color.FromArgb(215, 65, 67);
		AddButton(Glyph.Complete, "复制截图  Enter 或 Ctrl+C", () => CompleteRequested?.Invoke()).ForeColor = Accent;
		Size = new Size(BarWidth, BarHeight);
		SetColor(Palette[0]);
		SetSelectedTool(DrawingTool.Move);
		UpdateHistory(false, false);
		ResumeLayout();
	}

	public Size Fit(int dpi, int availableWidth)
	{
		float desired = dpi / 96f;
		bool wrap = availableWidth < BarWidth * Math.Min(1f, desired * 0.85f);
		int width = wrap ? CompactWidth : BarWidth;
		float scale = Math.Min(desired, Math.Max(1, availableWidth) / (float)width);
		return new Size((int)Math.Round(width * scale), (int)Math.Round(BarHeight * (wrap ? 2 : 1) * scale));
	}

	private void AddTool(DrawingTool tool, Glyph glyph, string tip)
	{
		_tools[tool] = AddButton(glyph, tip, () => ToolSelected?.Invoke(tool));
	}

	private IconButton AddButton(Glyph glyph, string tip, Action click, int width = ButtonWidth)
	{
		var button = new IconButton(glyph, tip);
		button.Click += (_, _) => click();
		_buttons.Add((button, _nextX, width));
		_nextX += width;
		_tips.SetToolTip(button, tip);
		Controls.Add(button);
		return button;
	}

	private void AddSeparator()
	{
		_separators.Add(_nextX + SeparatorWidth / 2);
		_nextX += SeparatorWidth;
	}

	public void SetSelectedTool(DrawingTool tool)
	{
		foreach (var (name, button) in _tools)
			button.Selected = name == tool;
	}

	public void SetColor(Color color, int index = -1)
	{
		_style.ForeColor = color;
		_style.Invalidate();
	}

	public void SetWidth(float value) => _width = float.IsFinite(value) ? Math.Clamp(value, 2f, 18f) : 4f;

	public void UpdateHistory(bool canUndo, bool canRedo)
	{
		_undo.Enabled = canUndo;
		_redo.Enabled = canRedo;
	}

	public void ShowHint(string text) => _tips.SetToolTip(this, text);

	private void ShowStyleMenu()
	{
		_styleMenu?.Dispose();
		_styleMenu = new ToolStripDropDown { Padding = Padding.Empty, BackColor = Color.White };
		var panel = new Panel { BackColor = Color.White };
		int cell = Math.Max(26, (int)Math.Round(32 * DeviceDpi / 96f));
		int margin = cell / 4;
		panel.Size = new Size(7 * cell + margin * 2, 2 * cell + margin * 2);
		string[] names = { "红色", "黄色", "绿色", "蓝色", "紫色", "白色", "黑色" };
		for (int i = 0; i < Palette.Length; i++)
		{
			int index = i;
			var swatch = new IconButton(Glyph.Color, names[i])
			{
				ForeColor = Palette[i],
				Selected = Palette[i].ToArgb() == _style.ForeColor.ToArgb(),
				Bounds = new Rectangle(margin + i * cell, margin, cell, cell)
			};
			swatch.Click += (_, _) =>
			{
				_styleMenu.Close();
				SetColor(Palette[index], index);
				ColorChanged?.Invoke(Palette[index], index);
			};
			panel.Controls.Add(swatch);
		}
		int slot = 7 * cell / Weights.Length;
		for (int i = 0; i < Weights.Length; i++)
		{
			float width = Weights[i];
			string tip = $"线宽 {width} px · 字号 {(12 + width * 2.5f) * DeviceDpi / 96f:0} px";
			var weight = new IconButton(Glyph.Weight, tip)
			{
				Weight = width,
				Selected = Math.Abs(_width - width) < 0.5f,
				Bounds = new Rectangle(margin + i * slot, margin + cell, slot, cell)
			};
			weight.Click += (_, _) =>
			{
				_styleMenu.Close();
				SetWidth(width);
				WidthChanged?.Invoke(width);
			};
			_tips.SetToolTip(weight, tip);
			panel.Controls.Add(weight);
		}
		_styleMenu.Items.Add(new ToolStripControlHost(panel) { Margin = Padding.Empty, Padding = Padding.Empty });
		_styleMenu.Show(_style, new Point(0, _style.Height + 3));
	}

	protected override void OnResize(EventArgs e)
	{
		base.OnResize(e);
		if (Width < 2 || Height < 2 || _buttons == null) return;
		bool wrap = TwoRows;
		int rowHeight = wrap ? Height / 2 : Height;
		float sx = Width / (float)(wrap ? CompactWidth : BarWidth);
		int h = (int)Math.Round(ButtonWidth * Math.Min(sx, rowHeight / (float)BarHeight));
		foreach (var (button, x, width) in _buttons)
		{
			bool second = wrap && x >= _actionOffset + PaddingX;
			float start = x, end = x + width;
			if (second) { start -= _actionOffset; end -= _actionOffset; }
			else if (wrap)
			{
				float stretch = (CompactWidth - 2 * PaddingX) / (float)(_actionOffset - SeparatorWidth);
				start = PaddingX + (x - PaddingX) * stretch;
				end = PaddingX + (x + width - PaddingX) * stretch;
			}
			int left = (int)Math.Round(start * sx);
			int right = (int)Math.Round(end * sx);
			int top = (rowHeight - h) / 2 + (second ? Height - rowHeight : 0);
			button.SetBounds(left, top, right - left, h);
		}
		using var corners = Rounded(0, 0, Width, Height, rowHeight * 0.2f);
		Region = new Region(corners);
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		base.OnPaint(e);
		if (Width < 2 || Height < 2) return;
		e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
		bool wrap = TwoRows;
		int rowHeight = wrap ? Height / 2 : Height;
		using var path = Rounded(0.5f, 0.5f, Width - 1, Height - 1, rowHeight * 0.2f);
		using var pen = new Pen(Line, 1f);
		e.Graphics.DrawPath(pen, path);
		foreach (int x in _separators)
		{
			if (wrap && x == _separators[0])
			{
				e.Graphics.DrawLine(pen, rowHeight / 4, rowHeight, Width - rowHeight / 4, rowHeight);
				continue;
			}
			int px = (int)Math.Round((wrap ? x - _actionOffset : x) * Width / (float)(wrap ? CompactWidth : BarWidth));
			e.Graphics.DrawLine(pen, px, Height - rowHeight * 3 / 4, px, Height - rowHeight / 4);
		}
	}

	internal Rectangle StyleBounds => _style.Bounds;

	// Hidden forms skip child controls in DrawToBitmap. Reuse each real paint handler without showing the form.
	internal void RenderTo(Graphics g, Point origin)
	{
		var saved = g.Save();
		g.TranslateTransform(origin.X, origin.Y);
		using var path = Rounded(0, 0, Width, Height, (TwoRows ? Height / 2 : Height) * 0.2f);
		g.FillPath(Brushes.White, path);
		using var paint = new PaintEventArgs(g, ClientRectangle);
		InvokePaint(this, paint);
		foreach (var (button, _, _) in _buttons)
		{
			var cell = g.Save();
			g.TranslateTransform(button.Left, button.Top);
			g.SetClip(button.ClientRectangle, CombineMode.Intersect);
			using var args = new PaintEventArgs(g, button.ClientRectangle);
			InvokePaint(button, args);
			g.Restore(cell);
		}
		g.Restore(saved);
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			_styleMenu?.Dispose();
			_tips.Dispose();
		}
		base.Dispose(disposing);
	}

	private static GraphicsPath Rounded(float x, float y, float width, float height, float radius)
	{
		var path = new GraphicsPath();
		float d = 2 * radius;
		path.AddArc(x, y, d, d, 180, 90);
		path.AddArc(x + width - d, y, d, d, 270, 90);
		path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
		path.AddArc(x, y + height - d, d, d, 90, 90);
		path.CloseFigure();
		return path;
	}

	private enum Glyph
	{
		Move, Rectangle, Ellipse, Arrow, Pen, Text, Mosaic, Cover, Style, Color, Weight,
		Ocr, Translate, Pin, Scroll, Undo, Redo, Reselect, Save, Cancel, Complete
	}

	// Draw all icons on a 24-unit grid. This avoids symbol-font fallback and uneven baselines.
	private sealed class IconButton : Button
	{
		private readonly Glyph _glyph;
		private bool _selected;
		private bool _hover;
		private bool _down;
		public float Weight { get; set; }
		public bool Selected
		{
			get => _selected;
			set { _selected = value; Invalidate(); }
		}

		public IconButton(Glyph glyph, string label)
		{
			_glyph = glyph;
			AccessibleName = label;
			TabStop = false;
			Cursor = Cursors.Hand;
			FlatStyle = FlatStyle.Flat;
			FlatAppearance.BorderSize = 0;
			BackColor = Color.White;
			ForeColor = Ink;
			DoubleBuffered = true;
			SetStyle(ControlStyles.ResizeRedraw, true);
		}

		protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); Invalidate(); }
		protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; base.OnMouseLeave(e); Invalidate(); }
		protected override void OnMouseDown(MouseEventArgs e) { _down = true; base.OnMouseDown(e); Invalidate(); }
		protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

		protected override void OnPaint(PaintEventArgs e)
		{
			if (Width < 2 || Height < 2) return;
			var g = e.Graphics;
			g.FillRectangle(Brushes.White, ClientRectangle);
			g.SmoothingMode = SmoothingMode.AntiAlias;
			if (Enabled && (_hover || _down || Selected))
			{
				Color bg = _down ? Color.FromArgb(219, 229, 226) : Selected ? Color.FromArgb(225, 247, 235) : Color.FromArgb(241, 243, 245);
				using var path = Rounded(1, 1, Width - 2, Height - 2, Height * 0.15f);
				using var brush = new SolidBrush(bg);
				g.FillPath(brush, path);
			}
			float scale = Math.Min(Width, Height) / 36f;
			float center = _glyph is Glyph.Ocr or Glyph.Translate ? scale * 17 : Width / 2f;
			g.TranslateTransform(center - 12 * scale, Height / 2f - 12 * scale);
			g.ScaleTransform(scale, scale);
			Color ink = !Enabled ? Color.FromArgb(184, 190, 195) : Selected && _glyph != Glyph.Color ? Accent : ForeColor;
			using var pen = new Pen(ink, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
			using var fill = new SolidBrush(ink);
			void LineTo(float a, float b, float c, float d) => g.DrawLine(pen, a, b, c, d);
			void Path(params Point[] points) => g.DrawLines(pen, points);
			void Caption(string text)
			{
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
				using var font = new Font("Microsoft YaHei UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
				using var format = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
				g.DrawString(text, font, fill, new RectangleF(26, 0, Width / scale - 31, 24), format);
			}
			switch (_glyph)
			{
			case Glyph.Move:
				LineTo(12, 2, 12, 22); LineTo(2, 12, 22, 12);
				Path(new(9, 5), new(12, 2), new(15, 5));
				Path(new(9, 19), new(12, 22), new(15, 19));
				Path(new(5, 9), new(2, 12), new(5, 15));
				Path(new(19, 9), new(22, 12), new(19, 15));
				break;
			case Glyph.Rectangle: g.DrawRectangle(pen, 3, 5, 18, 14); break;
			case Glyph.Ellipse: g.DrawEllipse(pen, 3, 3, 18, 18); break;
			case Glyph.Arrow:
				LineTo(4, 20, 20, 4);
				Path(new(9, 4), new(20, 4), new(20, 15));
				break;
			case Glyph.Pen:
				Path(new(3, 21), new(4, 16), new(17, 3), new(21, 7), new(8, 20), new(3, 21));
				LineTo(14, 6, 18, 10);
				break;
			case Glyph.Text:
				Path(new(4, 8), new(4, 4), new(20, 4), new(20, 8));
				LineTo(12, 4, 12, 20); LineTo(8, 20, 16, 20);
				break;
			case Glyph.Mosaic:
				for (int y = 0; y < 4; y++)
				for (int x = 0; x < 4; x++)
					if ((x + y) % 2 == 0) g.FillRectangle(fill, 4 + x * 4, 4 + y * 4, 4, 4);
				pen.Width = 1.2f;
				g.DrawRectangle(pen, 4, 4, 16, 16);
				break;
			case Glyph.Cover: g.FillRectangle(fill, 3, 5, 18, 14); break;
			case Glyph.Style:
			case Glyph.Color:
				float x0 = _glyph == Glyph.Style ? 1 : 4;
				g.FillEllipse(fill, x0, 4, 16, 16);
				if (ink.GetBrightness() > 0.9f) g.DrawEllipse(Pens.LightGray, x0, 4, 16, 16);
				if (_glyph == Glyph.Style)
				{
					pen.Color = Ink;
					Path(new(19, 11), new(21, 13), new(23, 11));
				}
				else if (Selected)
				{
					pen.Color = ink.GetBrightness() > 0.75f ? Ink : Color.White;
					Path(new(8, 12), new(11, 15), new(16, 9));
				}
				break;
			case Glyph.Weight:
				g.FillEllipse(fill, 12 - Weight / 2, 12 - Weight / 2, Weight, Weight);
				break;
			case Glyph.Ocr:
				Path(new(3, 8), new(3, 3), new(8, 3));
				Path(new(16, 3), new(21, 3), new(21, 8));
				Path(new(21, 16), new(21, 21), new(16, 21));
				Path(new(8, 21), new(3, 21), new(3, 16));
				Path(new(8, 17), new(12, 7), new(16, 17)); LineTo(10, 14, 14, 14);
				Caption("提取文字");
				break;
			case Glyph.Translate:
				LineTo(2, 5, 14, 5); LineTo(8, 2, 8, 5);
				g.DrawBezier(pen, 12, 5, 11, 10, 7, 15, 2, 17);
				g.DrawBezier(pen, 5, 8, 6, 11, 8, 13, 10, 14);
				Path(new(12, 21), new(17, 9), new(22, 21)); LineTo(14, 17, 20, 17);
				Caption("翻译");
				break;
			case Glyph.Pin:
				Path(new(7, 3), new(17, 3)); LineTo(12, 15, 12, 22);
				Path(new(8, 3), new(8, 10), new(4, 14), new(4, 15), new(20, 15), new(20, 14), new(16, 10), new(16, 3));
				break;
			case Glyph.Scroll:
				Path(new(4, 16), new(4, 3), new(20, 3), new(20, 16));
				LineTo(12, 7, 12, 21);
				Path(new(7, 16), new(12, 21), new(17, 16));
				pen.DashStyle = DashStyle.Dot;
				LineTo(4, 11, 20, 11);
				break;
			case Glyph.Redo:
			case Glyph.Undo:
				if (_glyph == Glyph.Redo) { g.TranslateTransform(24, 0); g.ScaleTransform(-1, 1); }
				Path(new(9, 4), new(3, 9), new(9, 14));
				LineTo(3, 9, 14, 9);
				g.DrawBezier(pen, 14, 9, 21, 9, 22, 15, 19, 19);
				break;
			case Glyph.Reselect:
				Path(new(6, 2), new(6, 18), new(22, 18));
				Path(new(2, 6), new(18, 6), new(18, 22));
				break;
			case Glyph.Save:
				LineTo(12, 3, 12, 15); Path(new(6, 10), new(12, 16), new(18, 10));
				Path(new(3, 16), new(3, 20), new(21, 20), new(21, 16));
				break;
			case Glyph.Cancel:
				pen.Width = 2.4f;
				LineTo(5, 5, 19, 19); LineTo(19, 5, 5, 19);
				break;
			case Glyph.Complete:
				pen.Width = 2.8f;
				Path(new(3, 12), new(9, 18), new(21, 5));
				break;
			}
		}
	}
}
