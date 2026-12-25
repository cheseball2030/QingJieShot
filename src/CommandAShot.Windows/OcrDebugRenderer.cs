using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace CommandAShot.Windows;

public static class OcrDebugRenderer
{
	public static Bitmap Render(Bitmap source, IReadOnlyList<OcrTextBlock> blocks)
	{
		Bitmap bitmap = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppPArgb);
		using Graphics graphics = Graphics.FromImage(bitmap);
		graphics.DrawImageUnscaled(source, 0, 0);
		graphics.SmoothingMode = SmoothingMode.None;
		graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
		using Pen pen = new Pen(Color.FromArgb(235, 235, 40, 40), 2f);
		using Pen pen2 = new Pen(Color.FromArgb(190, 30, 120, 255), 1f);
		using SolidBrush brush = new SolidBrush(Color.FromArgb(210, 255, 235, 0));
		using SolidBrush brush2 = new SolidBrush(Color.Black);
		using Font font = new Font("Consolas", 11f, FontStyle.Bold, GraphicsUnit.Pixel);
		foreach (OcrTextBlock block in blocks)
		{
			Rectangle rect = Rectangle.Round(block.Bounds);
			if (rect.Width < 1 || rect.Height < 1)
			{
				continue;
			}
			graphics.DrawRectangle(pen, rect);
			foreach (OcrWordBox word in block.Words)
			{
				Rectangle rect2 = Rectangle.Round(word.Bounds);
				if (rect2.Width > 0 && rect2.Height > 0)
				{
					graphics.DrawRectangle(pen2, rect2);
				}
			}
			string id = block.Id;
			SizeF sizeF = graphics.MeasureString(id, font);
			int num = Math.Max(0, rect.Top - (int)sizeF.Height - 2);
			RectangleF rect3 = new RectangleF(rect.Left, num, sizeF.Width + 4f, sizeF.Height + 2f);
			graphics.FillRectangle(brush, rect3);
			graphics.DrawString(id, font, brush2, rect3.Left + 2f, rect3.Top + 1f);
		}
		return bitmap;
	}
}
