using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace CommandAShot.Windows;

internal static class AppIcon
{
	public static Icon Create(out nint handle)
	{
		using Bitmap bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
		using (Graphics graphics = Graphics.FromImage(bitmap))
		{
			graphics.SmoothingMode = SmoothingMode.AntiAlias;
			graphics.Clear(Color.Transparent);
			using GraphicsPath path = RoundRect(new RectangleF(2f, 2f, 28f, 28f), 7f);
			using SolidBrush brush = new SolidBrush(Color.FromArgb(0, 158, 96));
			graphics.FillPath(brush, path);
			using Pen pen = new Pen(Color.White, 2.3f)
			{
				StartCap = LineCap.Round,
				EndCap = LineCap.Round,
				LineJoin = LineJoin.Round
			};
			graphics.DrawLines(pen, new PointF[3]
			{
				new PointF(9f, 11f),
				new PointF(9f, 8.5f),
				new PointF(12f, 8.5f)
			});
			graphics.DrawLines(pen, new PointF[3]
			{
				new PointF(20f, 8.5f),
				new PointF(23f, 8.5f),
				new PointF(23f, 11f)
			});
			graphics.DrawLines(pen, new PointF[3]
			{
				new PointF(9f, 21f),
				new PointF(9f, 23.5f),
				new PointF(12f, 23.5f)
			});
			graphics.DrawLines(pen, new PointF[3]
			{
				new PointF(20f, 23.5f),
				new PointF(23f, 23.5f),
				new PointF(23f, 21f)
			});
			graphics.DrawLines(pen, new PointF[3]
			{
				new PointF(12f, 16.5f),
				new PointF(15f, 19f),
				new PointF(21f, 12f)
			});
		}
		handle = bitmap.GetHicon();
		return Icon.FromHandle(handle);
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
}
