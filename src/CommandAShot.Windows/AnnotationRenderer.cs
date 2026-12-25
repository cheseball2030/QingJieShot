using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using CommandAShot.Core;

namespace CommandAShot.Windows;

internal static class AnnotationRenderer
{
	public static Bitmap CreateMosaic(Bitmap source, int block = 12)
	{
		block = Math.Max(2, block);
		int width = Math.Max(1, source.Width / block);
		int height = Math.Max(1, source.Height / block);
		using Bitmap image = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
		using (Graphics graphics = Graphics.FromImage(image))
		{
			graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
			graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
			graphics.DrawImage(source, new Rectangle(0, 0, width, height));
		}
		Bitmap bitmap = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppPArgb);
		using Graphics graphics2 = Graphics.FromImage(bitmap);
		graphics2.InterpolationMode = InterpolationMode.NearestNeighbor;
		graphics2.PixelOffsetMode = PixelOffsetMode.Half;
		graphics2.DrawImage(image, new Rectangle(0, 0, source.Width, source.Height));
		return bitmap;
	}

	public static void DrawMarks(Graphics graphics, ScreenshotDocument document, RectangleF clip, Bitmap? mosaic, Mark? editing = null)
	{
		GraphicsState gstate = graphics.Save();
		try
		{
			graphics.SmoothingMode = SmoothingMode.AntiAlias;
			graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
			graphics.SetClip(clip, CombineMode.Intersect);
			graphics.SetClip(new RectangleF(0f, 0f, document.PointSize.Width, document.PointSize.Height), CombineMode.Intersect);
			foreach (Mark item in document.Marks.Where((Mark m) => m.Tool == DrawingTool.Mosaic).Concat(document.Marks.Where((Mark m) => m.Tool != DrawingTool.Mosaic)))
			{
				if (item == editing) continue;
				PointF[] array = item.Points.Where((PointF p) => float.IsFinite(p.X) && float.IsFinite(p.Y)).ToArray();
				if (array.Length != 0 && float.IsFinite(item.Width))
				{
					DrawMark(graphics, item, array, mosaic, document.PointSize);
				}
			}
		}
		finally
		{
			graphics.Restore(gstate);
		}
	}

	private static void DrawMark(Graphics graphics, Mark mark, PointF[] points, Bitmap? mosaic, SizeF pointSize)
	{
		float num = (float.IsFinite(mark.Width) ? Math.Clamp(mark.Width, 1f, 64f) : 1f);
		Color color = mark.Color;
		using Pen pen = new Pen(color, num)
		{
			StartCap = LineCap.Round,
			EndCap = LineCap.Round,
			LineJoin = LineJoin.Round
		};
		using SolidBrush brush = new SolidBrush(color);
		switch (mark.Tool)
		{
		case DrawingTool.Text:
			if (mark.Text.Length > 0 && mark.TextWidth > 0)
			{
				using Font font = CreateTextFont(mark.TextSize);
				graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
				graphics.DrawString(mark.Text, font, brush, new RectangleF(points[0], new SizeF(mark.TextWidth, pointSize.Height)));
			}
			break;
		case DrawingTool.Pen:
			if (points.Length == 1)
			{
				graphics.FillEllipse(brush, points[0].X - num / 2f, points[0].Y - num / 2f, num, num);
			}
			else
			{
				graphics.DrawLines(pen, points);
			}
			break;
		case DrawingTool.Rectangle:
		case DrawingTool.Ellipse:
		{
			if (points.Length < 2)
			{
				break;
			}
			RectangleF rect2 = SelectionGeometry.ShapeRect(points[0], points[^1]);
			if (!(rect2.Width <= 0f) && !(rect2.Height <= 0f))
			{
				if (mark.Tool == DrawingTool.Ellipse)
				{
					graphics.DrawEllipse(pen, rect2);
				}
				else
				{
					graphics.DrawRectangle(pen, rect2.X, rect2.Y, rect2.Width, rect2.Height);
				}
			}
			break;
		}
		case DrawingTool.Arrow:
			if (points.Length >= 2)
			{
				DrawArrow(graphics, points[0], points[^1], color, num);
			}
			break;
		case DrawingTool.Cover:
		{
			if (points.Length < 2)
			{
				break;
			}
			RectangleF rect = SelectionGeometry.ShapeRect(points[0], points[^1]);
			if (!(rect.Width <= 0f) && !(rect.Height <= 0f))
			{
				SmoothingMode smoothingMode = graphics.SmoothingMode;
				graphics.SmoothingMode = SmoothingMode.None;
				using (SolidBrush brush2 = new SolidBrush(Color.FromArgb(255, color.R, color.G, color.B)))
				{
					graphics.FillRectangle(brush2, rect);
				}
				graphics.SmoothingMode = smoothingMode;
			}
			break;
		}
		case DrawingTool.Mosaic:
			if (mosaic != null)
			{
				DrawMosaic(graphics, points, num, mosaic, pointSize);
			}
			break;
		}
	}

	internal static Font CreateTextFont(float pixels) =>
		new Font("Microsoft YaHei UI", Math.Clamp(pixels, 10f, 144f), FontStyle.Bold, GraphicsUnit.Pixel);

	private static void DrawMosaic(Graphics graphics, PointF[] points, float width, Bitmap mosaic, SizeF pointSize)
	{
		using GraphicsPath graphicsPath = new GraphicsPath();
		if (points.Length == 1)
		{
			graphicsPath.AddEllipse(points[0].X - width / 2f, points[0].Y - width / 2f, width, width);
		}
		else
		{
			graphicsPath.AddLines(points);
			using Pen pen = new Pen(Color.Black, width)
			{
				LineJoin = LineJoin.Round,
				StartCap = LineCap.Round,
				EndCap = LineCap.Round
			};
			try
			{
				graphicsPath.Widen(pen);
			}
			catch (Exception ex) when (((ex is ArgumentException || ex is OutOfMemoryException) ? 1 : 0) != 0)
			{
				return;
			}
		}
		GraphicsState gstate = graphics.Save();
		try
		{
			graphics.SetClip(graphicsPath, CombineMode.Intersect);
			graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
			graphics.PixelOffsetMode = PixelOffsetMode.Half;
			graphics.DrawImage(mosaic, 0f, 0f, pointSize.Width, pointSize.Height);
		}
		finally
		{
			graphics.Restore(gstate);
		}
	}

	private static void DrawArrow(Graphics graphics, PointF start, PointF end, Color color, float width)
	{
		float num = end.X - start.X;
		float num2 = end.Y - start.Y;
		float num3 = MathF.Sqrt(num * num + num2 * num2);
		if (!float.IsFinite(num3) || num3 <= 0.1f)
		{
			return;
		}
		float num4 = num / num3;
		float num5 = num2 / num3;
		if (num3 < 2f)
		{
			return;
		}
		float num6 = MathF.Max(1f, num3 * 0.65f);
		float num7 = Math.Clamp(width * 3.5f, MathF.Min(12f, num6), num6);
		float num8 = num7 * 0.43f;
		PointF pointF = new PointF(end.X - num4 * num7, end.Y - num5 * num7);
		using Pen pen = new Pen(color, width)
		{
			StartCap = LineCap.Round,
			EndCap = LineCap.Round
		};
		graphics.DrawLine(pen, start, new PointF(pointF.X + num4 * width / 2f, pointF.Y + num5 * width / 2f));
		using SolidBrush brush = new SolidBrush(color);
		PointF[] points = new PointF[3]
		{
			end,
			new PointF(pointF.X - num5 * num8, pointF.Y + num4 * num8),
			new PointF(pointF.X + num5 * num8, pointF.Y - num4 * num8)
		};
		graphics.FillPolygon(brush, points);
	}

	public static Bitmap RenderSelection(Bitmap source, ScreenshotDocument document, Bitmap? mosaic)
	{
		Rectangle pixelRect = document.PixelRect;
		if (pixelRect.Width <= 0 || pixelRect.Height <= 0)
		{
			throw new InvalidOperationException("选区为空。");
		}
		RectangleF snappedSelection = document.SnappedSelection;
		if (snappedSelection.Width <= 0f || snappedSelection.Height <= 0f)
		{
			throw new InvalidOperationException("选区无效。");
		}
		Bitmap bitmap = new Bitmap(pixelRect.Width, pixelRect.Height, PixelFormat.Format32bppPArgb);
		using Graphics graphics = Graphics.FromImage(bitmap);
		graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
		graphics.DrawImage(source, new Rectangle(0, 0, pixelRect.Width, pixelRect.Height), pixelRect.X, pixelRect.Y, pixelRect.Width, pixelRect.Height, GraphicsUnit.Pixel);
		float sx = (float)pixelRect.Width / snappedSelection.Width;
		float sy = (float)pixelRect.Height / snappedSelection.Height;
		graphics.ScaleTransform(sx, sy);
		graphics.TranslateTransform(0f - snappedSelection.Left, 0f - snappedSelection.Top);
		DrawMarks(graphics, document, snappedSelection, mosaic);
		return bitmap;
	}
}
