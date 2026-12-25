using System;
using System.Drawing;

namespace CommandAShot.Core;

public static class SelectionGeometry
{
	private const float HandleRadius = 9f;

	public static bool IsFinite(PointF p)
	{
		if (float.IsFinite(p.X))
		{
			return float.IsFinite(p.Y);
		}
		return false;
	}

	public static bool IsFinite(SizeF s)
	{
		if (float.IsFinite(s.Width))
		{
			return float.IsFinite(s.Height);
		}
		return false;
	}

	public static bool IsUsable(RectangleF r)
	{
		if (float.IsFinite(r.X) && float.IsFinite(r.Y) && float.IsFinite(r.Width))
		{
			return float.IsFinite(r.Height);
		}
		return false;
	}

	public static PointF Clamp(PointF point, RectangleF bounds)
	{
		return new PointF(Math.Clamp(point.X, bounds.Left, bounds.Right), Math.Clamp(point.Y, bounds.Top, bounds.Bottom));
	}

	public static RectangleF Normalize(PointF a, PointF b, RectangleF bounds)
	{
		if (!IsFinite(a) || !IsFinite(b) || !IsUsable(bounds))
		{
			return RectangleF.Empty;
		}
		a = Clamp(a, bounds);
		b = Clamp(b, bounds);
		return RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
	}

	public static PointF HandlePoint(RectangleF rect, SelectionHandle handle)
	{
		return handle switch
		{
			SelectionHandle.TopLeft => new PointF(rect.Left, rect.Top), 
			SelectionHandle.Top => new PointF(rect.Left + rect.Width / 2f, rect.Top), 
			SelectionHandle.TopRight => new PointF(rect.Right, rect.Top), 
			SelectionHandle.Right => new PointF(rect.Right, rect.Top + rect.Height / 2f), 
			SelectionHandle.BottomRight => new PointF(rect.Right, rect.Bottom), 
			SelectionHandle.Bottom => new PointF(rect.Left + rect.Width / 2f, rect.Bottom), 
			SelectionHandle.BottomLeft => new PointF(rect.Left, rect.Bottom), 
			SelectionHandle.Left => new PointF(rect.Left, rect.Top + rect.Height / 2f), 
			_ => PointF.Empty, 
		};
	}

	public static SelectionHandle? HandleAt(PointF point, RectangleF rect)
	{
		SelectionHandle? result = null;
		float num = float.MaxValue;
		SelectionHandle[] values = Enum.GetValues<SelectionHandle>();
		foreach (SelectionHandle selectionHandle in values)
		{
			PointF b = HandlePoint(rect, selectionHandle);
			float num2 = Distance(point, b);
			if (num2 < num)
			{
				num = num2;
				result = selectionHandle;
			}
		}
		if (!(num <= 9f))
		{
			return null;
		}
		return result;
	}

	public static RectangleF Move(RectangleF rect, SizeF delta, RectangleF bounds)
	{
		if (!IsUsable(rect) || !IsUsable(bounds))
		{
			return rect;
		}
		float max = MathF.Max(bounds.Left, bounds.Right - rect.Width);
		float max2 = MathF.Max(bounds.Top, bounds.Bottom - rect.Height);
		float x = Math.Clamp(rect.Left + delta.Width, bounds.Left, max);
		float y = Math.Clamp(rect.Top + delta.Height, bounds.Top, max2);
		return new RectangleF(x, y, rect.Width, rect.Height);
	}

	public static RectangleF Resize(RectangleF rect, SelectionHandle handle, PointF point, RectangleF bounds)
	{
		PointF pointF = Clamp(point, bounds);
		float val = rect.Left;
		float val2 = rect.Top;
		float val3 = rect.Right;
		float val4 = rect.Bottom;
		switch (handle)
		{
		case SelectionHandle.TopLeft:
			val = pointF.X;
			val2 = pointF.Y;
			break;
		case SelectionHandle.Top:
			val2 = pointF.Y;
			break;
		case SelectionHandle.TopRight:
			val3 = pointF.X;
			val2 = pointF.Y;
			break;
		case SelectionHandle.Right:
			val3 = pointF.X;
			break;
		case SelectionHandle.BottomRight:
			val3 = pointF.X;
			val4 = pointF.Y;
			break;
		case SelectionHandle.Bottom:
			val4 = pointF.Y;
			break;
		case SelectionHandle.BottomLeft:
			val = pointF.X;
			val4 = pointF.Y;
			break;
		case SelectionHandle.Left:
			val = pointF.X;
			break;
		}
		return RectangleF.FromLTRB(Math.Min(val, val3), Math.Min(val2, val4), Math.Max(val, val3), Math.Max(val2, val4));
	}

	public static PointF ConstrainedEndpoint(PointF start, PointF end, RectangleF bounds, bool arrow)
	{
		PointF result = Clamp(start, bounds);
		float num = end.X - result.X;
		float num2 = end.Y - result.Y;
		if (!float.IsFinite(num) || !float.IsFinite(num2))
		{
			return result;
		}
		float num3 = MathF.Sqrt(num * num + num2 * num2);
		if (!float.IsFinite(num3) || num3 <= 0f)
		{
			return result;
		}
		PointF pointF;
		if (arrow)
		{
			int num4 = ((int)MathF.Round(MathF.Atan2(num2, num) / ((float)Math.PI / 4f)) + 8) % 8;
			float num5 = 1f / MathF.Sqrt(2f);
			PointF[] array = new PointF[8]
			{
				new PointF(1f, 0f),
				new PointF(num5, num5),
				new PointF(0f, 1f),
				new PointF(0f - num5, num5),
				new PointF(-1f, 0f),
				new PointF(0f - num5, 0f - num5),
				new PointF(0f, -1f),
				new PointF(num5, 0f - num5)
			};
			pointF = new PointF(array[num4].X * num3, array[num4].Y * num3);
		}
		else
		{
			float num6 = MathF.Max(MathF.Abs(num), MathF.Abs(num2));
			pointF = new PointF((num < 0f) ? (0f - num6) : num6, (num2 < 0f) ? (0f - num6) : num6);
		}
		float num7 = 1f;
		if (pointF.X > 0f)
		{
			num7 = MathF.Min(num7, (bounds.Right - result.X) / pointF.X);
		}
		else if (pointF.X < 0f)
		{
			num7 = MathF.Min(num7, (result.X - bounds.Left) / (0f - pointF.X));
		}
		if (pointF.Y > 0f)
		{
			num7 = MathF.Min(num7, (bounds.Bottom - result.Y) / pointF.Y);
		}
		else if (pointF.Y < 0f)
		{
			num7 = MathF.Min(num7, (result.Y - bounds.Top) / (0f - pointF.Y));
		}
		num7 = MathF.Max(0f, num7);
		return Clamp(new PointF(result.X + pointF.X * num7, result.Y + pointF.Y * num7), bounds);
	}

	public static RectangleF ToolbarFrame(RectangleF selection, SizeF size, RectangleF bounds)
	{
		float num = MathF.Min(size.Width, MathF.Max(0f, bounds.Width - 16f));
		float num2 = MathF.Min(size.Height, MathF.Max(0f, bounds.Height - 16f));
		float value = selection.Right - num;
		value = Math.Clamp(value, bounds.Left + 8f, MathF.Max(bounds.Left + 8f, bounds.Right - num - 8f));
		float num3 = selection.Top - num2 - 12f;
		if (num3 < bounds.Top + 8f)
		{
			num3 = selection.Bottom + 12f;
		}
		if (num3 + num2 > bounds.Bottom - 8f)
		{
			num3 = bounds.Top + 12f;
		}
		return new RectangleF(MathF.Max(bounds.Left, value), num3, num, num2);
	}

	public static Rectangle PixelRect(RectangleF selection, SizeF pointSize, SizeF imageSize)
	{
		if (!IsFinite(pointSize) || !IsFinite(imageSize) || pointSize.Width <= 0f || pointSize.Height <= 0f || imageSize.Width <= 0f || imageSize.Height <= 0f || !IsUsable(selection))
		{
			return Rectangle.Empty;
		}
		RectangleF rectangleF = RectangleF.Intersect(b: new RectangleF(0f, 0f, pointSize.Width, pointSize.Height), a: RectangleF.FromLTRB(Math.Min(selection.Left, selection.Right), Math.Min(selection.Top, selection.Bottom), Math.Max(selection.Left, selection.Right), Math.Max(selection.Top, selection.Bottom)));
		if (rectangleF.IsEmpty || rectangleF.Width <= 0f || rectangleF.Height <= 0f)
		{
			return Rectangle.Empty;
		}
		float num = imageSize.Width / pointSize.Width;
		float num2 = imageSize.Height / pointSize.Height;
		int num3 = Math.Max(0, (int)MathF.Floor(rectangleF.Left * num));
		int num4 = Math.Max(0, (int)MathF.Floor(rectangleF.Top * num2));
		int num5 = Math.Min((int)imageSize.Width, (int)MathF.Ceiling(rectangleF.Right * num));
		int num6 = Math.Min((int)imageSize.Height, (int)MathF.Ceiling(rectangleF.Bottom * num2));
		if (num5 <= num3 || num6 <= num4)
		{
			return Rectangle.Empty;
		}
		return Rectangle.FromLTRB(num3, num4, num5, num6);
	}

	public static RectangleF SnappedSelection(Rectangle pixelRect, SizeF pointSize, SizeF imageSize)
	{
		if (pixelRect.IsEmpty || pointSize.Width <= 0f || pointSize.Height <= 0f)
		{
			return RectangleF.Empty;
		}
		float num = imageSize.Width / pointSize.Width;
		float num2 = imageSize.Height / pointSize.Height;
		return new RectangleF((float)pixelRect.Left / num, (float)pixelRect.Top / num2, (float)pixelRect.Width / num, (float)pixelRect.Height / num2);
	}

	public static RectangleF ShapeRect(PointF a, PointF b)
	{
		return RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
	}

	public static float Distance(PointF a, PointF b)
	{
		return MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
	}
}
