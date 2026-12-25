using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CommandAShot.Core;

namespace CommandAShot.Windows;

internal static class UiPreview
{
	public static int Run(string[] args)
	{
		try
		{
			const int width = 1320, height = 840;
			var screen = Screen.PrimaryScreen ?? throw new InvalidOperationException("没有可用的显示器。");
			using Bitmap source = CreateSynthetic(width, height);
			using var overlay = new OverlayForm(source, screen, new AppSettings(), _ => { }, _ => { });
			overlay.Bounds = new Rectangle(0, 0, width, height);
			overlay.PreparePreview(new RectangleF(316, 144, 954, 464));
			AddSampleMarks(overlay.Document);
			using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
			using (var graphics = Graphics.FromImage(bitmap))
			{
				overlay.RenderTo(graphics);
				var toolbar = overlay.Controls.OfType<ToolbarControl>().Single();
				toolbar.RenderTo(graphics, toolbar.Location);
			}
			string output = ResolveOutput(args);
			Directory.CreateDirectory(Path.GetDirectoryName(output)!);
			bitmap.Save(output, ImageFormat.Png);
			if (args.Contains("--lens")) OverlayForm.CheckCaptureAssist(Path.ChangeExtension(output, ".lens.png"));
			if (!args.Contains("--quiet")) MessageBox.Show("UI 预览已生成\n" + output, "Command A Shot");
			return 0;
		}
		catch (Exception ex)
		{
			if (!args.Contains("--quiet")) MessageBox.Show("生成 UI 预览失败\n" + ex.Message + ErrorLog.MessageSuffix(ex, "UiPreview"), "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			return 1;
		}
	}

	private static string ResolveOutput(string[] args)
	{
		int index = Array.FindIndex(args, a => a.Equals("--ui-preview", StringComparison.OrdinalIgnoreCase));
		if (index >= 0 && index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
			return Path.GetFullPath(args[index + 1]);
		var option = args.FirstOrDefault(a => a.StartsWith("--ui-preview=", StringComparison.OrdinalIgnoreCase));
		return option == null
			? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CommandAShot", "ui-preview.png")
			: Path.GetFullPath(option["--ui-preview=".Length..]);
	}

	private static void AddSampleMarks(ScreenshotDocument doc)
	{
		var accent = ToolbarControl.Palette[0];
		doc.Marks.Clear();
		doc.Marks.Add(new Mark
		{
			Tool = DrawingTool.Rectangle, Color = accent, Width = 3,
			Points = { new PointF(418, 311), new PointF(771, 354) }
		});
		doc.Marks.Add(new Mark
		{
			Tool = DrawingTool.Arrow, Color = accent, Width = 5,
			Points = { new PointF(930, 290), new PointF(785, 331) }
		});
		doc.Marks.Add(new Mark
		{
			Tool = DrawingTool.Text, Color = accent, Text = "提前了半小时", TextSize = 24, TextWidth = 260,
			Points = { new PointF(940, 264) }
		});
	}

	// The conversation, names and schedule are fixtures, independent of desktop and clipboard.
	internal static Bitmap CreateSynthetic(int width, int height)
	{
		var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
		using var g = Graphics.FromImage(bitmap);
		g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
		g.SmoothingMode = SmoothingMode.AntiAlias;
		g.Clear(Color.FromArgb(240, 242, 245));
		static Color Rgb(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));
		void Box(int x, int y, int w, int h, int rgb, int radius = 12)
		{
			using var brush = new SolidBrush(Rgb(rgb));
			using var path = new GraphicsPath();
			int d = radius * 2;
			path.AddArc(x, y, d, d, 180, 90);
			path.AddArc(x + w - d, y, d, d, 270, 90);
			path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
			path.AddArc(x, y + h - d, d, d, 90, 90);
			path.CloseFigure();
			g.FillPath(brush, path);
		}
		void Label(string text, int x, int y, int px = 20, int rgb = 0x20262A, bool bold = false)
		{
			using var font = new Font("Microsoft YaHei UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
			using var brush = new SolidBrush(Rgb(rgb));
			g.DrawString(text, font, brush, x, y);
		}
		void Avatar(string text, int x, int y, int rgb)
		{
			Box(x, y, 46, 46, rgb, 13);
			Label(text, x + 10, y + 9, 20, 0xFFFFFF, true);
		}

		g.FillRectangle(Brushes.White, 0, 0, 269, height);
		g.FillRectangle(Brushes.White, 270, 0, width - 270, 80);
		Label("消息", 26, 23, 24, bold: true);
		Label("周末骑行小组 (8)", 310, 24, 23, bold: true);
		Label("···", 1240, 19, 30, bold: true);
		Box(12, 90, 245, 80, 0xE1F3EB);
		Avatar("骑", 26, 106, 0x44876F);
		Label("周末骑行小组", 85, 104, 17, bold: true);
		Label("小松发来了一条消息", 85, 133, 15, 0x727A80);
		Avatar("影", 26, 193, 0x6682AB);
		Label("摄影交流", 85, 191, 17, bold: true);
		Label("新相册已更新", 85, 220, 15, 0x727A80);
		Label("今天  18:32", 748, 101, 15, 0x808992);
		Avatar("松", 346, 181, 0x44876F);
		Label("小松", 406, 174, 16, 0x707980);
		Box(406, 205, 460, 65, 0xFFFFFF);
		Label("周六我们早点出发，趁着凉快到湖边。", 425, 222, 21);
		Box(406, 287, 460, 128, 0xFFFFFF);
		Label("08:30   湖畔公园地铁站 B 口集合", 426, 317, 21, bold: true);
		Label("09:00   沿绿道骑行，全程约 18 公里", 426, 364, 20);
		Avatar("舟", 1194, 445, 0x4B78B0);
		Box(834, 445, 344, 65, 0xC0F0A2);
		Label("收到！我带上头盔和打气筒。", 851, 463, 21);
		Avatar("柚", 346, 530, 0xCB8558);
		Box(406, 530, 365, 56, 0xFFFFFF);
		Label("明天见，记得带水和防晒霜！", 425, 544, 20);
		Box(310, 714, 970, 102, 0xFFFFFF);
		Label("输入消息", 335, 740, 18, 0x9BA3A9);
		return bitmap;
	}
}

