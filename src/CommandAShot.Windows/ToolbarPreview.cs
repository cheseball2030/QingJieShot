using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CommandAShot.Windows;

/// <summary>
/// Renders the real <see cref="ToolbarControl"/> to a PNG for UI inspection:
/// <c>--toolbar-preview &lt;png path&gt;</c>. No screen capture, no clipboard, no network.
/// </summary>
internal static class ToolbarPreview
{
	public static int Run(string[] args)
	{
		string output = ResolveOutput(args);
		try
		{
			string? directory = Path.GetDirectoryName(output);
			if (!string.IsNullOrEmpty(directory))
			{
				Directory.CreateDirectory(directory);
			}
			using var bar = new ToolbarControl { Location = new Point(24, 26) };
			bar.Size = bar.Fit(bar.DeviceDpi, 1800);
			using var bitmap = new Bitmap(bar.Width + 48, bar.Height + 52, PixelFormat.Format32bppPArgb);
			using (var graphics = Graphics.FromImage(bitmap))
			{
				graphics.Clear(Color.FromArgb(242, 244, 246));
				bar.RenderTo(graphics, bar.Location);
			}
			// Dump layout details (helps diagnose misaligned buttons).
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			sb.AppendLine("toolbar dpi=" + bar.DeviceDpi + " size=" + bar.Width + "x" + bar.Height);
			DumpLayout(bar, sb, bar.Left, bar.Top);
			File.WriteAllText(Path.Combine(directory ?? ".", Path.GetFileNameWithoutExtension(output) + "-layout.txt"), sb.ToString());

			// 6x crop around the color/width button ("●") for close inspection.
			Rectangle styleRect = bar.StyleBounds;
			styleRect.Offset(bar.Location);
			if (styleRect != Rectangle.Empty)
			{
				Rectangle cropRect = Rectangle.FromLTRB(
					Math.Max(0, styleRect.Left - 24), Math.Max(0, styleRect.Top - 12),
					Math.Min(bitmap.Width, styleRect.Right + 24), Math.Min(bitmap.Height, styleRect.Bottom + 12));
				using Bitmap crop = bitmap.Clone(cropRect, bitmap.PixelFormat);
				using Bitmap cropZoom = new Bitmap(crop.Width * 6, crop.Height * 6);
				using (Graphics graphics3 = Graphics.FromImage(cropZoom))
				{
					graphics3.InterpolationMode = InterpolationMode.NearestNeighbor;
					graphics3.PixelOffsetMode = PixelOffsetMode.Half;
					graphics3.DrawImage(crop, 0, 0, cropZoom.Width, cropZoom.Height);
				}
				cropZoom.Save(Path.Combine(directory ?? ".", Path.GetFileNameWithoutExtension(output) + "-style6x.png"), ImageFormat.Png);
			}
			bitmap.Save(output, ImageFormat.Png);
			string zoomPath = Path.Combine(directory ?? ".", Path.GetFileNameWithoutExtension(output) + "-zoom3x.png");
			using Bitmap zoomed = new Bitmap(bitmap.Width * 3, bitmap.Height * 3);
			using (Graphics graphics2 = Graphics.FromImage(zoomed))
			{
				graphics2.InterpolationMode = InterpolationMode.NearestNeighbor;
				graphics2.PixelOffsetMode = PixelOffsetMode.Half;
				graphics2.DrawImage(bitmap, 0, 0, zoomed.Width, zoomed.Height);
			}
			zoomed.Save(zoomPath, ImageFormat.Png);
			return 0;
		}
		catch (Exception ex)
		{
			try
			{
				Console.Error.WriteLine("toolbar-preview failed: " + ex);
			}
			catch (Exception)
			{
			}
			return 1;
		}
	}

	private static void DumpLayout(Control control, System.Text.StringBuilder sb, int offsetX, int offsetY)
	{
		foreach (Control item in control.Controls)
		{
			int x = offsetX + item.Left;
			int y = offsetY + item.Top;
			string text = (item.AccessibleName ?? item.Text ?? string.Empty).Replace("\r", " ").Replace("\n", " ");
			sb.AppendLine(string.Format("{0} text='{1}' abs={2},{3} {4}x{5} font={6} {7:0.#}pt margin={8} size={9}",
				item.GetType().Name, text, x, y, item.Width, item.Height,
				item.Font?.Name, item.Font?.SizeInPoints, item.Margin, item.Size));
			DumpLayout(item, sb, x, y);
		}
	}

	private static string ResolveOutput(string[] args)
	{
		int num = Array.FindIndex(args, (string arg) => arg.Equals("--toolbar-preview", StringComparison.OrdinalIgnoreCase));
		if (num >= 0 && args.Length > num + 1 && !args[num + 1].StartsWith("--", StringComparison.Ordinal))
		{
			return Path.GetFullPath(args[num + 1]);
		}
		string? text = args.FirstOrDefault((string arg) => arg.StartsWith("--toolbar-preview=", StringComparison.OrdinalIgnoreCase));
		if (text != null)
		{
			return Path.GetFullPath(text.Substring("--toolbar-preview=".Length));
		}
		return Path.Combine(Environment.CurrentDirectory, "toolbar-preview.png");
	}
}
