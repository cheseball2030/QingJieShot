using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;

namespace CommandAShot.Windows;

/// <summary>一行可选择的 OCR 文字热区（overlay 物理像素坐标）。</summary>
internal sealed class OcrHotspotLine
{
	public string Id { get; }
	public string Text { get; }
	public string? Translated { get; set; }
	/// <summary>overlay 坐标（= 选区偏移 + 裁剪图像素坐标）。</summary>
	public RectangleF Box { get; }
	/// <summary>裁剪图相对坐标（用于生成原位翻译图）。</summary>
	public RectangleF CropBox { get; }

	public OcrHotspotLine(string id, string text, RectangleF box, RectangleF cropBox)
	{
		Id = id;
		Text = text;
		Box = box;
		CropBox = cropBox;
	}
}

/// <summary>
/// 在原截图上叠加可选择的文字区域。
/// </summary>
internal sealed class OcrTextView
{
	public const int HighlightAlpha = 64;

	public static readonly Color SelectionFill = Color.FromArgb(HighlightAlpha, 7, 193, 96);
	public static readonly Color SelectionBorder = Color.FromArgb(7, 193, 96);
	public static readonly Color HoverFill = Color.FromArgb(38, 7, 193, 96);

	private readonly List<OcrHotspotLine> _lines = new List<OcrHotspotLine>();

	private int _selStart;

	private int _selEnd;

	private int _hover = -1;

	public bool HasSelection => _lines.Count > 0 && _selStart >= 0 && _selEnd >= _selStart;

	public int SelectionStart => _selStart;

	public int SelectionEnd => _selEnd;

	public void SetLines(IEnumerable<OcrHotspotLine> lines)
	{
		_lines.Clear();
		_lines.AddRange(lines);
		_hover = -1;
		SelectAll();
	}

	public void Clear()
	{
		_lines.Clear();
		_selStart = 0;
		_selEnd = -1;
		_hover = -1;
	}

	public void SelectAll()
	{
		if (_lines.Count == 0)
		{
			_selStart = 0;
			_selEnd = -1;
		}
		else
		{
			_selStart = 0;
			_selEnd = _lines.Count - 1;
		}
	}

	public void SelectRange(int a, int b)
	{
		if (_lines.Count != 0)
		{
			a = Math.Clamp(a, 0, _lines.Count - 1);
			b = Math.Clamp(b, 0, _lines.Count - 1);
			_selStart = Math.Min(a, b);
			_selEnd = Math.Max(a, b);
		}
	}

	public void SetHover(int line)
	{
		_hover = line;
	}

	/// <summary>命中检测：返回 overlay 坐标点所在行；hitPadding 为容差。</summary>
	public int HitTest(PointF point, float hitPadding = 2f)
	{
		int candidate = -1;
		for (int i = 0; i < _lines.Count; i++)
		{
			RectangleF box = _lines[i].Box;
			if (box.Contains(point))
			{
				return i;
			}
			box.Inflate(hitPadding, hitPadding);
			if (candidate < 0 && box.Contains(point))
			{
				candidate = i;
			}
		}
		return candidate;
	}

	/// <summary>同一行有多栏时同时考虑横向距离。</summary>
	public int NearestLine(PointF point)
	{
		if (_lines.Count == 0)
		{
			return -1;
		}
		int best = 0;
		float bestDistance = float.MaxValue;
		for (int i = 0; i < _lines.Count; i++)
		{
			RectangleF box = _lines[i].Box;
			float dx = point.X - Math.Clamp(point.X, box.Left, box.Right);
			float dy = point.Y - Math.Clamp(point.Y, box.Top, box.Bottom);
			float distance = dx * dx + dy * dy * 4f;
			if (distance < bestDistance)
			{
				bestDistance = distance;
				best = i;
			}
		}
		return best;
	}

	public string GetSelectedText(bool translated)
	{
		return JoinLines(_selStart, _selEnd, translated);
	}

	public string GetAllText(bool translated)
	{
		return JoinLines(0, _lines.Count - 1, translated);
	}

	/// <summary>仅在明确选择合并时处理断行，保留行内的空格和标点。</summary>
	internal static string MergeLines(string text)
	{
		var result = new StringBuilder(text.Length);
		foreach (string line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
		{
			if (result.Length > 0)
			{
				char left = result[result.Length - 1], right = line[0];
				if (!IsCjk(left) && !IsCjk(right) &&
				    !"([{-/\\@#_".Contains(left) && !".,;:!?)]}/%_".Contains(right))
					result.Append(' ');
			}
			result.Append(line);
		}
		return result.ToString();

		static bool IsCjk(char c) => c is >= '\u3000' and <= '\u30ff' or >= '\u3400' and <= '\u9fff' or
			>= '\uf900' and <= '\ufaff' or >= '\uff01' and <= '\uff60' or '“' or '”' or '‘' or '’' or '…';
	}

	public int GetSelectedLineCount()
	{
		if (!HasSelection)
		{
			return 0;
		}
		return _selEnd - _selStart + 1;
	}

	private string JoinLines(int from, int to, bool translated)
	{
		if (_lines.Count == 0 || from < 0 || to < from)
		{
			return string.Empty;
		}
		from = Math.Clamp(from, 0, _lines.Count - 1);
		to = Math.Clamp(to, 0, _lines.Count - 1);
		List<string> parts = new List<string>(to - from + 1);
		for (int i = from; i <= to; i++)
		{
			string text = (translated ? _lines[i].Translated : _lines[i].Text) ?? string.Empty;
			if (!string.IsNullOrWhiteSpace(text))
			{
				parts.Add(text.Trim());
			}
		}
		return string.Join(Environment.NewLine, parts);
	}

	/// <summary>只画高亮（原文不重绘，保持原图文字可读）。</summary>
	public void PaintHighlight(Graphics graphics)
	{
		if (_lines.Count == 0)
		{
			return;
		}
		graphics.SmoothingMode = SmoothingMode.AntiAlias;
		for (int i = 0; i < _lines.Count; i++)
		{
			RectangleF box = _lines[i].Box;
			if (box.Width < 1f || box.Height < 1f)
			{
				continue;
			}
			bool selected = HasSelection && i >= _selStart && i <= _selEnd;
			if (!selected)
			{
				if (i == _hover)
				{
					using GraphicsPath hoverPath = RoundRect(box, 2f);
					using SolidBrush hoverBrush = new SolidBrush(HoverFill);
					graphics.FillPath(hoverBrush, hoverPath);
				}
				continue;
			}
			using (GraphicsPath path = RoundRect(box, 2f))
			{
				using SolidBrush brush = new SolidBrush(SelectionFill);
				graphics.FillPath(brush, path);
			}
			using Pen underline = new Pen(SelectionBorder, 1f);
			graphics.DrawLine(underline, box.Left, box.Bottom, box.Right, box.Bottom);
		}
	}

	public static GraphicsPath RoundRect(RectangleF rect, float radius)
	{
		GraphicsPath path = new GraphicsPath();
		float r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f);
		float d = r * 2f;
		path.AddArc(rect.Left, rect.Top, d, d, 180f, 90f);
		path.AddArc(rect.Right - d, rect.Top, d, d, 270f, 90f);
		path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
		path.AddArc(rect.Left, rect.Bottom - d, d, d, 90f, 90f);
		path.CloseFigure();
		return path;
	}
}
