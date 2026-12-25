using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using CommandAShot.Core;

namespace CommandAShot.Windows;

public sealed partial class OverlayForm : Form
{
	private enum DragMode
	{
		None,
		Select,
		Move,
		Resize,
		Draw
	}

	private readonly Bitmap _screenImage;

	private readonly Screen _screen;

	private readonly AppSettings _settings;

	private readonly Action<AppSettings> _settingsChanged;

	private readonly Action<bool> _onFinish;

	private readonly ToolbarControl _toolbar;

	private readonly ScreenshotDocument _document;

	private readonly DocumentHistory _history = new DocumentHistory();

	private DragMode _dragMode;

	private DrawingTool _tool;

	private Color _color;

	private float _width;

	private bool _selected;

	private PointF _dragStart;

	private RectangleF _dragRect;

	private SelectionHandle? _resizeHandle;

	private EditSnapshot? _beforeDrag;

	private Bitmap? _mosaic;

	private bool _finished;

	private bool _saveDialogOpen;

	private bool _copying;

	private OcrOverlayController? _ocr;

	private OcrOverlayController OcrView => _ocr ??= new OcrOverlayController(this);

	private readonly DeepSeekClient? _providedDeepSeek;

	public ScreenshotDocument Document => _document;

	internal AppSettings Settings => _settings;

	internal Action<AppSettings> SettingsSaver => _settingsChanged;

	internal DeepSeekClient? ProvidedDeepSeek => _providedDeepSeek;

	internal Func<string, string?> ReadTranslationKey { get; set; } = CredentialStore.Load;

	internal bool HasSelection => _selected && _document.Selection.Width > 0.5f && _document.Selection.Height > 0.5f;

	private Bitmap? MosaicImage
	{
		get
		{
			if (!_document.Marks.Any((Mark m) => m.Tool == DrawingTool.Mosaic))
			{
				return null;
			}
			return _mosaic ?? (_mosaic = AnnotationRenderer.CreateMosaic(_screenImage));
		}
	}
	public OverlayForm(Bitmap screenImage, Screen screen, AppSettings settings, Action<AppSettings> settingsChanged, Action<bool> onFinish, DeepSeekClient? deepSeekClient = null)
	{
		_screenImage = screenImage;
		_screen = screen;
		_settings = settings;
		_settingsChanged = settingsChanged;
		_onFinish = onFinish;
		_providedDeepSeek = deepSeekClient;
		base.FormBorderStyle = FormBorderStyle.None;
		base.StartPosition = FormStartPosition.Manual;
		base.AutoScaleMode = AutoScaleMode.None;
		base.Bounds = screen.Bounds;
		base.TopMost = true;
		base.ShowInTaskbar = false;
		base.KeyPreview = true;
		DoubleBuffered = true;
		BackColor = Color.Black;
		Cursor = Cursors.Cross;
		SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, value: true);
		_document = new ScreenshotDocument(new SizeF(screenImage.Width, screenImage.Height), new SizeF(screenImage.Width, screenImage.Height));
		_color = ToolbarControl.Palette[Math.Clamp(settings.ColorIndex, 0, ToolbarControl.Palette.Length - 1)];
		_width = (float.IsFinite(settings.BrushWidth) ? Math.Clamp(settings.BrushWidth, 2f, 18f) : 4f);
		_toolbar = new ToolbarControl { Visible = false };
		_toolbar.ToolSelected += delegate(DrawingTool tool)
		{
			SetTool(tool);
			Focus();
		};
		_toolbar.ColorChanged += delegate(Color color, int index)
		{
			_color = color;
			_settings.ColorIndex = index;
			_settingsChanged(_settings);
			if (_editor != null)
			{
				ApplyTextStyle(_color, _editor.Font.Size);
				return;
			}
			if (_tool == DrawingTool.Move)
			{
				SetTool(DrawingTool.Pen);
			}
			Focus();
		};
		_toolbar.WidthChanged += delegate(float value)
		{
			_width = (float.IsFinite(value) ? Math.Clamp(value, 2f, 18f) : 4f);
			_settings.BrushWidth = _width;
			_settingsChanged(_settings);
			if (_editor != null)
			{
				ApplyTextStyle(_editor.ForeColor, TextPixels);
				return;
			}
			Focus();
		};
		_toolbar.UndoRequested += delegate
		{
			Undo();
			Focus();
		};
		_toolbar.RedoRequested += delegate
		{
			Redo();
			Focus();
		};
		_toolbar.ReselectRequested += Reselect;
		_toolbar.SaveRequested += SaveAndClose;
		_toolbar.CancelRequested += Cancel;
		_toolbar.CompleteRequested += CopyAndClose;
		_toolbar.OcrRequested += RequestOcr;
		_toolbar.TranslateRequested += RequestTranslation;
		_toolbar.PinRequested += PinSelection;
		_toolbar.ScrollRequested += BeginScrollCapture;
		base.Controls.Add(_toolbar);
		_toolbar.SetColor(_color, _settings.ColorIndex);
		_toolbar.SetWidth(_width);
		_toolbar.SetSelectedTool(_tool);
		_toolbar.UpdateHistory(canUndo: false, canRedo: false);
	}

	internal void PreparePreview(RectangleF selection)
	{
		_document.Selection = selection;
		_selected = true;
		_tool = DrawingTool.Move;
		_document.Marks.Add(new Mark
		{
			Tool = DrawingTool.Rectangle,
			Points = new List<PointF>
			{
				new PointF(selection.Left + 120f, selection.Top + 90f),
				new PointF(selection.Left + 360f, selection.Top + 230f)
			},
			Color = _color,
			Width = _width
		});
		_toolbar.Visible = true;
		_toolbar.SetSelectedTool(_tool);
		_toolbar.SetColor(_color, _settings.ColorIndex);
		_toolbar.SetWidth(_width);
		_toolbar.UpdateHistory(canUndo: true, canRedo: false);
		UpdateToolbar();
		Invalidate();
	}

	protected override void OnShown(EventArgs e)
	{
		base.OnShown(e);
		ForegroundHelper.Force(this);
		Focus();
		if (!_selected) UpdateCaptureAssist(PointToClient(Cursor.Position));
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		PaintCore(e.Graphics);
	}

	/// <summary>预览用：直接走真实绘制逻辑（不依赖 WM_PRINT/DrawToBitmap）。</summary>
	internal void RenderTo(Graphics graphics)
	{
		PaintCore(graphics);
	}

	private void PaintCore(Graphics graphics)
	{
		graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
		graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
		graphics.SmoothingMode = SmoothingMode.AntiAlias;
		graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
		graphics.DrawImageUnscaled(_screenImage, 0, 0);
		RectangleF selection = _document.Selection;
		bool flag = selection.Width > 0.5f && selection.Height > 0.5f;
		using (SolidBrush brush = new SolidBrush(Color.FromArgb(130, 0, 0, 0)))
		{
			if (!flag)
			{
				graphics.FillRectangle(brush, base.ClientRectangle);
			}
			else
			{
				float width = Math.Clamp(selection.Left, 0f, base.ClientSize.Width);
				float num = Math.Clamp(selection.Top, 0f, base.ClientSize.Height);
				float num2 = Math.Clamp(selection.Right, 0f, base.ClientSize.Width);
				float num3 = Math.Clamp(selection.Bottom, 0f, base.ClientSize.Height);
				graphics.FillRectangle(brush, 0f, 0f, base.ClientSize.Width, num);
				graphics.FillRectangle(brush, 0f, num3, base.ClientSize.Width, Math.Max(0f, (float)base.ClientSize.Height - num3));
				graphics.FillRectangle(brush, 0f, num, width, Math.Max(0f, num3 - num));
				graphics.FillRectangle(brush, num2, num, Math.Max(0f, (float)base.ClientSize.Width - num2), Math.Max(0f, num3 - num));
			}
		}
		if (_ocr?.IsActive == true)
		{
			AnnotationRenderer.DrawMarks(graphics, _document, selection, MosaicImage);
			_ocr.Paint(graphics);
			return;
		}
		if (flag)
		{
			if (_selected)
			{
				AnnotationRenderer.DrawMarks(graphics, _document, selection, MosaicImage, _editingMark);
			}
			using (Pen pen = new Pen(Color.FromArgb(0, 200, 100), 2f))
			{
				graphics.DrawRectangle(pen, selection.X, selection.Y, selection.Width, selection.Height);
			}
			if (_selected)
			{
				SelectionHandle[] values = Enum.GetValues<SelectionHandle>();
				foreach (SelectionHandle handle in values)
				{
					PointF pointF = SelectionGeometry.HandlePoint(selection, handle);
					RectangleF rect = new RectangleF(pointF.X - 4f, pointF.Y - 4f, 8f, 8f);
					graphics.FillRectangle(Brushes.White, rect);
					using Pen pen2 = new Pen(Color.FromArgb(0, 175, 88), 1.5f);
					graphics.DrawRectangle(pen2, rect.X, rect.Y, rect.Width, rect.Height);
				}
			}
			Rectangle pixelRect = _document.PixelRect;
			DrawDimensionLabel(graphics, $"{pixelRect.Width} × {pixelRect.Height}", selection);
		}
		if (!_selected) PaintCaptureAssist(graphics);
		else if (_tool == DrawingTool.Text) DrawTextHint(graphics);
	}

	private void DrawDimensionLabel(Graphics graphics, string text, RectangleF selection)
	{
		using Font font = new Font("Segoe UI", 9f, FontStyle.Bold);
		var size = graphics.MeasureString(text, font);
		size.Width += 16;
		size.Height += 6;
		float x = Math.Clamp(selection.Left, 8f, Math.Max(8f, ClientSize.Width - size.Width - 8f));
		float y = selection.Top - size.Height - 8;
		if (y < 8) y = selection.Bottom + 8;
		y = Math.Min(y, Math.Max(8, ClientSize.Height - size.Height - 8));
		var label = new RectangleF(x, y, size.Width, size.Height);
		if (_selected && label.IntersectsWith(_toolbar.Bounds))
		{
			label.Y = _toolbar.Top > selection.Top
				? _toolbar.Bottom + 5
				: _toolbar.Top - size.Height - 5;
			if (label.Y < 8 || label.Bottom > ClientSize.Height - 8)
				label.Y = _toolbar.Top > 8 + size.Height ? _toolbar.Top - size.Height - 5 : _toolbar.Bottom + 5;
		}
		using GraphicsPath path = RoundRect(label, 6f);
		using SolidBrush brush = new SolidBrush(Color.FromArgb(215, 30, 30, 30));
		graphics.FillPath(brush, path);
		graphics.DrawString(text, font, Brushes.White, label.X + 8, label.Y + 3);
	}

	private void DrawBubble(Graphics graphics, string text, float x, float y)
	{
		using Font font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
		SizeF sizeF = graphics.MeasureString(text, font);
		float num = sizeF.Width + 20f;
		float num2 = sizeF.Height + 10f;
		x = Math.Clamp(x, 8f, Math.Max(8f, (float)base.ClientSize.Width - num - 8f));
		y = Math.Clamp(y, 8f, Math.Max(8f, (float)base.ClientSize.Height - num2 - 8f));
		using GraphicsPath path = RoundRect(new RectangleF(x, y, num, num2), 7f);
		using SolidBrush brush = new SolidBrush(Color.FromArgb(235, 20, 20, 20));
		graphics.FillPath(brush, path);
		using Pen pen = new Pen(Color.FromArgb(80, 255, 255, 255), 1f);
		graphics.DrawPath(pen, path);
		graphics.DrawString(text, font, Brushes.White, x + 10f, y + 5f);
	}

	private static GraphicsPath RoundRect(RectangleF rect, float radius)
	{
		GraphicsPath graphicsPath = new GraphicsPath();
		float num = radius * 2f;
		graphicsPath.AddArc(rect.Left, rect.Top, num, num, 180f, 90f);
		graphicsPath.AddArc(rect.Right - num, rect.Top, num, num, 270f, 90f);
		graphicsPath.AddArc(rect.Right - num, rect.Bottom - num, num, num, 0f, 90f);
		graphicsPath.AddArc(rect.Left, rect.Bottom - num, num, num, 90f, 90f);
		graphicsPath.CloseFigure();
		return graphicsPath;
	}

	private void SetTool(DrawingTool tool)
	{
		FinishText();
		_tool = tool;
		_toolbar.SetSelectedTool(tool);
		_toolbar.SetColor(_color, _settings.ColorIndex);
		Cursor = ((tool == DrawingTool.Move) ? Cursors.Default : Cursors.Cross);
		Invalidate();
	}

	protected override void OnMouseDown(MouseEventArgs e)
	{
		base.OnMouseDown(e);
		if (_saveDialogOpen)
		{
			return;
		}
		if (_ocr?.IsActive == true)
		{
			_ocr.HandleMouseDown(e);
			return;
		}
		if (e.Button == MouseButtons.Middle && _editor == null && _document.Selection.Contains(e.Location))
		{
			PinSelection();
			return;
		}
		if (e.Button == MouseButtons.Right)
		{
			if (_editor != null) { FinishText(cancel: true); return; }
			Cancel();
		}
		else
		{
			if (e.Button != MouseButtons.Left)
			{
				return;
			}
			Focus();
			if (_editor != null)
			{
				FinishText();
				return;
			}
			if (_selected && _tool == DrawingTool.Text && _document.Selection.Contains(e.Location))
			{
				StartText(e.Location);
				return;
			}
			PointF pointF = (_dragStart = new PointF(e.X, e.Y));
			_dragRect = _document.Selection;
			_beforeDrag = _document.Snapshot();
			if (!_selected)
			{
				_document.Selection = RectangleF.Empty;
				_dragMode = DragMode.Select;
				base.Capture = true;
				Invalidate();
			}
			else if (_tool == DrawingTool.Move)
			{
				SelectionHandle? selectionHandle = SelectionGeometry.HandleAt(pointF, _document.Selection);
				if (selectionHandle.HasValue)
				{
					SelectionHandle valueOrDefault = selectionHandle.GetValueOrDefault();
					_resizeHandle = valueOrDefault;
					_dragMode = DragMode.Resize;
					base.Capture = true;
				}
				else if (_document.Selection.Contains(pointF))
				{
					if (e.Clicks >= 2)
					{
						_dragMode = DragMode.None;
						_beforeDrag = null;
						CopyAndClose();
					}
					else
					{
						_dragMode = DragMode.Move;
						base.Capture = true;
					}
				}
				else
				{
					_dragMode = DragMode.None;
					_beforeDrag = null;
				}
			}
			else if (_document.Selection.Contains(pointF))
			{
				_dragMode = DragMode.Draw;
				base.Capture = true;
				bool flag = _tool is DrawingTool.Mosaic or DrawingTool.Cover;
				float width = (flag ? Math.Max(_width * 5f, 20f) : _width);
				_document.Marks.Add(new Mark
				{
					Tool = _tool,
					Points = { pointF },
					Color = _color,
					Width = width
				});
				Invalidate();
			}
			else
			{
				_dragMode = DragMode.None;
				_beforeDrag = null;
			}
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (_ocr?.IsActive == true)
		{
			_ocr.HandleMouseMove(e);
			return;
		}
		if (!_selected) UpdateCaptureAssist(e.Location);
		if (_dragMode == DragMode.None)
		{
			UpdateCursor(new PointF(e.X, e.Y));
			return;
		}
		RectangleF bounds = new RectangleF(0f, 0f, base.ClientSize.Width, base.ClientSize.Height);
		PointF pointF = SelectionGeometry.Clamp(new PointF(e.X, e.Y), bounds);
		switch (_dragMode)
		{
		case DragMode.Select:
			_document.Selection = SelectionGeometry.Normalize(_dragStart, pointF, bounds);
			break;
		case DragMode.Resize:
		{
			SelectionHandle? resizeHandle = _resizeHandle;
			if (resizeHandle.HasValue)
			{
				SelectionHandle valueOrDefault = resizeHandle.GetValueOrDefault();
				_document.Selection = SelectionGeometry.Resize(_dragRect, valueOrDefault, pointF, bounds);
			}
			break;
		}
		case DragMode.Move:
		{
			SizeF delta = new SizeF(pointF.X - _dragStart.X, pointF.Y - _dragStart.Y);
			_document.Selection = SelectionGeometry.Move(_dragRect, delta, bounds);
			break;
		}
		case DragMode.Draw:
		{
			if (_document.Marks.Count == 0)
			{
				break;
			}
			List<Mark> marks = _document.Marks;
			Mark mark = marks[marks.Count - 1];
			DrawingTool tool = mark.Tool;
			if (tool is DrawingTool.Pen or DrawingTool.Mosaic)
			{
				List<PointF> points = mark.Points;
				if (SelectionGeometry.Distance(points[points.Count - 1], pointF) >= 0.6f)
				{
					mark.Points.Add(pointF);
				}
				break;
			}
			PointF item = pointF;
			if ((Control.ModifierKeys & Keys.Shift) != 0)
			{
				item = SelectionGeometry.ConstrainedEndpoint(_dragStart, pointF, _document.Selection, mark.Tool == DrawingTool.Arrow);
			}
			mark.Points = new List<PointF> { _dragStart, item };
			break;
		}
		}
		if (_selected)
		{
			UpdateToolbar();
		}
		Invalidate();
	}

	protected override void OnMouseUp(MouseEventArgs e)
	{
		base.OnMouseUp(e);
		if (_ocr?.IsActive == true)
		{
			_ocr.HandleMouseUp(e);
			return;
		}
		if (_dragMode == DragMode.None)
		{
			return;
		}
		if (_dragMode == DragMode.Select)
		{
			// Account for the last pixel even if the move event was coalesced.
			var selection = SelectionGeometry.Normalize(_dragStart, e.Location, ClientRectangle);
			if (selection.Width < 4 && selection.Height < 4) selection = GetClickSelection(_dragStart);
			_selected = selection.Width >= 4 && selection.Height >= 4;
			_document.Selection = _selected ? selection : RectangleF.Empty;
		}
		else if (_beforeDrag is EditSnapshot before)
		{
			if (_document.Selection.Width < 4 || _document.Selection.Height < 4)
			{
				_document.Restore(before);
			}
			else if (_dragMode == DragMode.Draw && _document.Marks.Count > 0)
			{
				Mark mark = _document.Marks[^1];
				bool needsEnd = mark.Tool is DrawingTool.Rectangle or DrawingTool.Ellipse or DrawingTool.Arrow or DrawingTool.Cover;
				if (needsEnd && (mark.Points.Count < 2 || mark.Points[0] == mark.Points[^1]))
					_document.Marks.RemoveAt(_document.Marks.Count - 1);
				else
					_history.Push(before);
			}
			else if (_document.Selection != before.Selection)
			{
				_history.Push(before);
			}
		}
		_dragMode = DragMode.None;
		_resizeHandle = null;
		_dragStart = PointF.Empty;
		_beforeDrag = null;
		base.Capture = false;
		SelectionReady();
	}

	private void UpdateCursor(PointF point)
	{
		if (_selected && _tool == DrawingTool.Move)
		{
			Cursor = SelectionGeometry.HandleAt(point, _document.Selection) switch
			{
				SelectionHandle.TopLeft or SelectionHandle.BottomRight => Cursors.SizeNWSE,
				SelectionHandle.TopRight or SelectionHandle.BottomLeft => Cursors.SizeNESW,
				SelectionHandle.Top or SelectionHandle.Bottom => Cursors.SizeNS,
				SelectionHandle.Left or SelectionHandle.Right => Cursors.SizeWE,
				_ => _document.Selection.Contains(point) ? Cursors.Hand : Cursors.Cross
			};
			return;
		}
		Cursor = _selected && _tool == DrawingTool.Text && _document.Selection.Contains(point) ? Cursors.IBeam : Cursors.Cross;
	}

	private void UpdateToolbar()
	{
		if (_ocr?.IsActive == true)
		{
			_toolbar.Visible = false;
			return;
		}
		if (!_selected || _document.Selection.Width <= 0f || _document.Selection.Height <= 0f)
		{
			_toolbar.Visible = false;
			return;
		}
		SizeF size = _toolbar.Fit(DeviceDpi, ClientSize.Width - 16);
		RectangleF value = SelectionGeometry.ToolbarFrame(_document.Selection, size, new RectangleF(0f, 0f, base.ClientSize.Width, base.ClientSize.Height));
		if (_document.Selection.Bottom + size.Height + 20 <= ClientSize.Height)
			value.Y = _document.Selection.Bottom + 12;
		_toolbar.Bounds = Rectangle.Round(value);
		_toolbar.Visible = true;
		_toolbar.BringToFront();
	}

	private void UpdateHistory()
	{
		_toolbar.UpdateHistory(_history.CanUndo, _history.CanRedo);
	}

	private void Undo()
	{
		FinishText();
		if (_dragMode == DragMode.None)
		{
			EditSnapshot? editSnapshot = _history.Undo(_document.Snapshot());
			if (editSnapshot.HasValue)
			{
				_document.Restore(editSnapshot.Value);
				_selected = _document.Selection.Width > 0f && _document.Selection.Height > 0f;
				UpdateToolbar();
				UpdateHistory();
				Invalidate();
			}
		}
	}

	private void Redo()
	{
		FinishText();
		if (_dragMode == DragMode.None)
		{
			EditSnapshot? editSnapshot = _history.Redo(_document.Snapshot());
			if (editSnapshot.HasValue)
			{
				_document.Restore(editSnapshot.Value);
				_selected = _document.Selection.Width > 0f && _document.Selection.Height > 0f;
				UpdateToolbar();
				UpdateHistory();
				Invalidate();
			}
		}
	}

	private void Reselect()
	{
		FinishText(cancel: true);
		_ocr?.ExitOcr();
		if (_dragMode == DragMode.None)
		{
			_selected = false;
			_document.Selection = RectangleF.Empty;
			_document.Marks.Clear();
			_history.Clear();
			_toolbar.Visible = false;
			SetTool(DrawingTool.Move);
			UpdateCaptureAssist(PointToClient(Cursor.Position));
			UpdateHistory();
			Invalidate();
			Focus();
		}
	}

	private void RequestOcr() => StartReading(translate: false);

	private void RequestTranslation() => StartReading(translate: true);

	private void StartReading(bool translate)
	{
		if (!HasSelection || _dragMode != DragMode.None || _finished || _copying || _ocr?.IsActive == true) return;
		if (translate) ActionAfterSelection = CaptureAction.Translate;
		FinishText();
		RememberRegion();
		Focus();
		OcrView.StartOcr(translate);
	}

	internal void FinishQuickOcr() => Finish(success: true);

	protected override void OnMouseWheel(MouseEventArgs e)
	{
		if (_ocr?.IsActive == true)
		{
			_ocr.HandleMouseWheel(e);
			return;
		}
		base.OnMouseWheel(e);
	}

	protected override void OnMouseLeave(EventArgs e)
	{
		base.OnMouseLeave(e);
		if (_ocr?.IsActive == true)
		{
			_ocr.HandleMouseLeave();
		}
	}

	internal void SetOcrViewActive(bool active)
	{
		_toolbar.Visible = !active && _selected;
		if (!active)
		{
			ActionAfterSelection = CaptureAction.Image;
			Cursor = ((_tool == DrawingTool.Move) ? Cursors.Default : Cursors.Cross);
			UpdateToolbar();
		}
	}

	internal void SetMouseCapture(bool capture)
	{
		base.Capture = capture;
	}

	internal void InvalidateRegion(Rectangle rect)
	{
		Invalidate(rect);
	}

	internal void InvalidateAll()
	{
		Invalidate();
	}

	internal void PrepareOcrPreviewDemo(RectangleF selection, OcrOutcome outcome, Rectangle pixelRect, Bitmap? sampleSource, string[]? translatedLines, bool showTranslated, string status, int[]? selectedRows = null, int hoverLine = -1, string? toast = null)
	{
		_document.Selection = selection;
		_selected = true;
		_tool = DrawingTool.Move;
		_toolbar.Visible = false;
		OcrView.LoadPreview(selection, outcome, pixelRect, sampleSource, translatedLines, showTranslated, status, selectedRows, hoverLine, toast);
	}

	internal void PrepareOcrLoadingPreviewDemo(RectangleF selection)
	{
		_document.Selection = selection;
		_selected = true;
		_tool = DrawingTool.Move;
		_toolbar.Visible = false;
		OcrView.LoadPreviewLoading(selection);
	}

	private Rectangle GetSelectionScreenRect()
	{
		RectangleF selection = _document.Selection;
		return new Rectangle(base.Left + (int)MathF.Round(selection.X), base.Top + (int)MathF.Round(selection.Y), Math.Max(1, (int)MathF.Round(selection.Width)), Math.Max(1, (int)MathF.Round(selection.Height)));
	}

	private async void CopyAndClose()
	{
		FinishText();
		if (_copying || !_selected || _document.PixelRect.Width <= 0)
		{
			return;
		}
		_copying = true;
		try
		{
			using Bitmap rendered = AnnotationRenderer.RenderSelection(_screenImage, _document, MosaicImage);
			using MemoryStream stream = new MemoryStream();
			rendered.Save(stream, ImageFormat.Png);
			DataObject data = ClipboardService.BuildImageData(rendered, stream.ToArray());
			bool copied = false;
			for (int attempt = 0; attempt < 4; attempt++)
			{
				copied = ClipboardService.TrySet(data);
				if (copied)
				{
					break;
				}
				await Task.Delay(60);
				if (base.IsDisposed || _finished)
				{
					return;
				}
			}
			if (!copied)
			{
				MessageBox.Show(this, "剪贴板正被其他程序占用，截图还没有复制。\n请稍后按 Enter 重试。", "剪贴板被占用", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
				return;
			}
			Finish(success: true);
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, "复制失败：" + ex.Message, "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
		finally
		{
			_copying = false;
		}
	}

	private void SaveAndClose()
	{
		FinishText();
		if (!_selected || _document.PixelRect.Width <= 0)
		{
			return;
		}
		using SaveFileDialog saveFileDialog = new SaveFileDialog
		{
			Filter = "PNG 图片 (*.png)|*.png",
			DefaultExt = "png",
			AddExtension = true,
			OverwritePrompt = true,
			RestoreDirectory = true,
			FileName = $"截图 {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png"
		};
		_saveDialogOpen = true;
		try
		{
			if (saveFileDialog.ShowDialog(this) != DialogResult.OK)
			{
				return;
			}
			using Bitmap image = AnnotationRenderer.RenderSelection(_screenImage, _document, MosaicImage);
			if (!SecureFile.WritePng(saveFileDialog.FileName, image))
			{
				MessageBox.Show(this, "图片已保存，但当前文件夹不支持收紧权限（可能不是 NTFS）。\n请确认这个位置可信。", "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
			}
			Finish(success: true);
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, "保存失败：" + ex.Message, "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
		finally
		{
			_saveDialogOpen = false;
		}
	}

	private void Cancel()
	{
		Finish(success: false);
	}

	private void Finish(bool success)
	{
		if (_finished)
		{
			return;
		}
		_finished = true;
		if (success) RememberRegion();
		try
		{
			_onFinish(success);
		}
		finally
		{
			Close();
		}
	}

	protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
	{
		if (_ocr?.IsActive == true && keyData != (Keys.Control | Keys.S))
			return _ocr.HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
		if (_editor != null)
		{
			return HandleTextKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
		}
		if (_ocr?.IsActive != true && HandleCaptureKey(keyData)) return true;
		switch (keyData)
		{
		case Keys.F3:
		case Keys.Control | Keys.T:
			PinSelection();
			return true;
		case Keys.Escape:
			Cancel();
			return true;
		case Keys.Return:
			CopyAndClose();
			return true;
		case Keys.C | Keys.Control:
			CopyAndClose();
			return true;
		case Keys.S | Keys.Control:
			SaveAndClose();
			return true;
		case Keys.Z | Keys.Control:
			if (_dragMode == DragMode.None)
			{
				Undo();
			}
			return true;
		case Keys.Y | Keys.Control:
		case Keys.Z | Keys.Shift | Keys.Control:
			if (_dragMode == DragMode.None)
			{
				Redo();
			}
			return true;
		case Keys.T:
		case Keys.F4:
			RequestOcr();
			return true;
		default:
			return base.ProcessCmdKey(ref msg, keyData);
		}
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		if (_ocr?.IsActive == true || _editor != null || _dragMode != DragMode.None)
		{
			return;
		}
		if ((e.Modifiers & (Keys.Shift | Keys.Control | Keys.Alt)) == 0 && _selected)
		{
			switch (e.KeyCode)
			{
			case Keys.W:
				SetTool(DrawingTool.Text);
				break;
			case Keys.V:
				SetTool(DrawingTool.Move);
				break;
			case Keys.P:
				SetTool(DrawingTool.Pen);
				break;
			case Keys.R:
				SetTool(DrawingTool.Rectangle);
				break;
			case Keys.O:
				SetTool(DrawingTool.Ellipse);
				break;
			case Keys.A:
				SetTool(DrawingTool.Arrow);
				break;
			case Keys.M:
				SetTool(DrawingTool.Mosaic);
				break;
			case Keys.B:
				SetTool(DrawingTool.Cover);
				break;
			}
		}
	}

	protected override void Dispose(bool disposing)
	{
		// Off-screen preview and regression forms never raise FormClosed.
		if (disposing) _ocr?.Dispose();
		base.Dispose(disposing);
	}

	protected override void OnFormClosed(FormClosedEventArgs e)
	{
		FinishText(cancel: true);
		_ocr?.Dispose();
		if (!_finished)
		{
			_finished = true;
			try
			{
				_onFinish(obj: false);
			}
			catch
			{
			}
		}
		_mosaic?.Dispose();
		_mosaic = null;
		_screenImage.Dispose();
		base.OnFormClosed(e);
	}
}
