using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace CommandAShot.Windows;

public static class CaptureService
{
	public static Bitmap Capture(Screen screen)
	{
		Rectangle bounds = screen.Bounds;
		if (bounds.Width <= 0 || bounds.Height <= 0)
		{
			throw new InvalidOperationException("显示器尺寸无效。");
		}
		Bitmap bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
		try
		{
			using Graphics graphics = Graphics.FromImage(bitmap);
			graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
			return bitmap;
		}
		catch (Exception ex) when (((ex is Win32Exception || ex is InvalidOperationException) ? 1 : 0) != 0)
		{
			bitmap.Dispose();
			throw new InvalidOperationException("无法读取屏幕画面。请确认没有启用受保护的视频/游戏画面，然后重试。", ex);
		}
	}

	public static Bitmap Crop(Bitmap source, Rectangle rect)
	{
		Rectangle rect2 = Rectangle.Intersect(new Rectangle(0, 0, source.Width, source.Height), rect);
		if (rect2.Width <= 0 || rect2.Height <= 0)
		{
			throw new InvalidOperationException("选区为空。");
		}
		return source.Clone(rect2, PixelFormat.Format32bppPArgb);
	}
}

