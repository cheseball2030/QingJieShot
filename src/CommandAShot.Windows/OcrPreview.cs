using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CommandAShot.Windows;

/// <summary>
/// `--ocr-preview [png路径|目录]`：合成图 + 真实本地 OCR（失败回退假 blocks），
/// 走真实 OverlayForm 绘制路径输出 5 张验收图：
///   {base}-result.png            识别结果（全选高亮 + 右侧面板）
///   {base}-translated.png        译文态（就地覆盖 + 原文按钮）
///   {base}-loading.png           识别中（骨架行 + 顶部进度条）
///   {base}-partial-selection.png 拖选 2 行 + 另一行 hover（图上/面板双向同步）
///   {base}-copied-toast.png      复制成功 toast
/// </summary>
internal static class OcrPreview
{
	private const int CanvasWidth = 1200;

	private const int CanvasHeight = 800;

	public static int Run(string[] args)
	{
		string requested = ResolveOutput(args);
		string directory = Path.GetDirectoryName(requested) ?? Environment.CurrentDirectory;
		string baseName = Path.GetFileNameWithoutExtension(requested);
		if (string.IsNullOrWhiteSpace(baseName))
		{
			baseName = "ocr";
		}
		foreach (string suffix in new string[6] { "-selected", "-translated", "-loading", "-result", "-partial-selection", "-copied-toast" })
		{
			if (baseName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
			{
				baseName = baseName.Substring(0, baseName.Length - suffix.Length);
			}
		}
		Directory.CreateDirectory(directory);
		string resultPath = Path.Combine(directory, baseName + "-result.png");
		string translatedPath = Path.Combine(directory, baseName + "-translated.png");
		string loadingPath = Path.Combine(directory, baseName + "-loading.png");
		string partialPath = Path.Combine(directory, baseName + "-partial-selection.png");
		string copiedPath = Path.Combine(directory, baseName + "-copied-toast.png");
		string logPath = Path.Combine(directory, baseName + "-preview.log");
		List<string> log = new List<string>();
		try
		{
			Screen? screen = Screen.PrimaryScreen ?? Screen.AllScreens.FirstOrDefault();
			if (screen == null)
			{
				File.WriteAllText(logPath, "没有可用显示器，无法生成预览。" + Environment.NewLine);
				return 1;
			}
			using Bitmap synthetic = CreateSynthetic(out RectangleF selection, out Rectangle pixelRect);
			using Bitmap crop = CaptureService.Crop(synthetic, pixelRect);
			bool fake = false;
			string note = string.Empty;
			OcrOutcome? outcome = null;
			try
			{
				outcome = Task.Run(() => RecognizePreferredAsync(crop)).GetAwaiter().GetResult();
			}
			catch (Exception ex)
			{
				fake = true;
				note = "本地 OCR 失败，使用假 blocks（" + ex.GetType().Name + "）：" + ex.Message;
			}
			if (outcome == null || string.IsNullOrWhiteSpace(outcome.Text) || outcome.Blocks.Count == 0)
			{
				fake = true;
				if (note.Length == 0)
				{
					note = "本地 OCR 未识别到文字，使用假 blocks 兜底。";
				}
				outcome = CreateFakeOutcome(pixelRect, note);
			}
			log.Add("canvas: " + CanvasWidth + "x" + CanvasHeight + ", selection=" + selection + ", dpi=" + GetDpiText());
			log.Add("ocr: " + (fake ? "fake" : "local-real") + ", lines=" + outcome.Blocks.Count + ", elapsedMs=" + outcome.ElapsedMs + ", lang=" + outcome.LanguageTag);
			foreach (OcrTextBlock block in outcome.Blocks)
			{
				log.Add("  " + block.Id + " | " + block.Text + " | " + block.Bounds);
			}
			if (note.Length > 0)
			{
				log.Add("note: " + note);
			}
			string[] translatedLines = BuildFakeTranslations(outcome);
			int lastLine = outcome.Blocks.Count - 1;
			int[] partialRows = new int[2] { 1, Math.Min(2, lastLine) };
			int partialHover = Math.Min(3, lastLine);
			// 1) 识别结果态（全选高亮 + 右侧面板）
			using (Bitmap image = RenderReady(synthetic, screen, selection, outcome, pixelRect, null, null, showTranslated: false, "本地 · " + outcome.ElapsedMs + " ms", note, null, -1, null))
			{
				log.Add("result -> " + resultPath + (TrySave(image, resultPath, log) ? " OK" : " FAIL"));
			}
			// 2) 译文态（就地覆盖 + 面板显示译文 + 原文按钮）
			using (Bitmap image2 = RenderReady(synthetic, screen, selection, outcome, pixelRect, new Bitmap(crop), translatedLines, showTranslated: true, "已翻译 · 312 ms", note, null, -1, null))
			{
				log.Add("translated -> " + translatedPath + (TrySave(image2, translatedPath, log) ? " OK" : " FAIL"));
			}
			// 3) 识别中态（骨架行 + 顶部进度条）
			using (Bitmap image3 = RenderLoading(synthetic, screen, selection, note))
			{
				log.Add("loading -> " + loadingPath + (TrySave(image3, loadingPath, log) ? " OK" : " FAIL"));
			}
			// 4) 部分选择 + hover（双向同步）
			using (Bitmap image4 = RenderReady(synthetic, screen, selection, outcome, pixelRect, null, null, showTranslated: false, "本地 · " + outcome.ElapsedMs + " ms", note, partialRows, partialHover, null))
			{
				log.Add("partial -> " + partialPath + (TrySave(image4, partialPath, log) ? " OK" : " FAIL"));
			}
			// 5) 复制成功 toast
			string copiedToast = "✓ 已复制 24 字（不写入剪贴板历史）";
			using (Bitmap image5 = RenderReady(synthetic, screen, selection, outcome, pixelRect, null, null, showTranslated: false, "本地 · " + outcome.ElapsedMs + " ms", note, null, -1, copiedToast))
			{
				log.Add("copied -> " + copiedPath + (TrySave(image5, copiedPath, log) ? " OK" : " FAIL"));
			}
		}
		catch (Exception ex2)
		{
			log.Add("FATAL: " + ex2);
			try
			{
				File.WriteAllText(logPath, string.Join(Environment.NewLine, log) + Environment.NewLine);
			}
			catch
			{
			}
			return 1;
		}
		try
		{
			File.WriteAllText(logPath, string.Join(Environment.NewLine, log) + Environment.NewLine);
		}
		catch
		{
		}
		return 0;
	}

	private static async Task<OcrOutcome> RecognizePreferredAsync(Bitmap crop)
	{
		try
		{
			OcrOutcome outcome = await OcrService.RecognizeAsync(crop, null, CancellationToken.None);
			if (outcome != null && (!string.IsNullOrWhiteSpace(outcome.Text) || outcome.Blocks.Count > 0))
			{
				return outcome;
			}
		}
		catch
		{
		}
		return await OcrService.RecognizeWindowsAsync(crop, "zh-Hans", CancellationToken.None);
	}

	private static string GetDpiText()
	{
		try
		{
			using Graphics graphics = Graphics.FromHwnd(IntPtr.Zero);
			return graphics.DpiX.ToString("0");
		}
		catch
		{
			return "?";
		}
	}

	private static Bitmap RenderReady(Bitmap screenImage, Screen screen, RectangleF selection, OcrOutcome outcome, Rectangle pixelRect, Bitmap? sampleSource, string[]? translatedLines, bool showTranslated, string badge, string note, int[]? selectedRows, int hoverLine, string? toast)
	{
		using Bitmap backing = new Bitmap(screenImage.Width, screenImage.Height, PixelFormat.Format32bppPArgb);
		using (Graphics backingGraphics = Graphics.FromImage(backing))
		{
			backingGraphics.DrawImageUnscaled(screenImage, 0, 0);
		}
		using OverlayForm form = new OverlayForm(backing, screen, new AppSettings(), delegate
		{
		}, delegate
		{
		});
		form.Bounds = new Rectangle(0, 0, screenImage.Width, screenImage.Height);
		form.PrepareOcrPreviewDemo(selection, outcome, pixelRect, sampleSource, translatedLines, showTranslated, badge, selectedRows, hoverLine, toast);
		Bitmap image = new Bitmap(screenImage.Width, screenImage.Height, PixelFormat.Format32bppPArgb);
		using (Graphics graphics = Graphics.FromImage(image))
		{
			form.RenderTo(graphics);
		}
		DrawNote(image, note);
		return image;
	}

	private static Bitmap RenderLoading(Bitmap screenImage, Screen screen, RectangleF selection, string note)
	{
		using Bitmap backing = new Bitmap(screenImage.Width, screenImage.Height, PixelFormat.Format32bppPArgb);
		using (Graphics backingGraphics = Graphics.FromImage(backing))
		{
			backingGraphics.DrawImageUnscaled(screenImage, 0, 0);
		}
		using OverlayForm form = new OverlayForm(backing, screen, new AppSettings(), delegate
		{
		}, delegate
		{
		});
		form.Bounds = new Rectangle(0, 0, screenImage.Width, screenImage.Height);
		form.PrepareOcrLoadingPreviewDemo(selection);
		Bitmap image = new Bitmap(screenImage.Width, screenImage.Height, PixelFormat.Format32bppPArgb);
		using (Graphics graphics = Graphics.FromImage(image))
		{
			form.RenderTo(graphics);
		}
		DrawNote(image, note);
		return image;
	}

	private static void DrawNote(Bitmap image, string note)
	{
		if (string.IsNullOrEmpty(note))
		{
			return;
		}
		using Graphics graphics = Graphics.FromImage(image);
		graphics.SmoothingMode = SmoothingMode.AntiAlias;
		graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
		using Font font = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
		SizeF size = graphics.MeasureString(note, font);
		RectangleF plate = new RectangleF(12f, image.Height - size.Height - 22f, size.Width + 16f, size.Height + 10f);
		using SolidBrush brush = new SolidBrush(Color.FromArgb(210, 255, 244, 214));
		using Pen pen = new Pen(Color.FromArgb(200, 214, 168, 40));
		using GraphicsPath path = OcrTextView.RoundRect(plate, 6f);
		graphics.FillPath(brush, path);
		graphics.DrawPath(pen, path);
		graphics.DrawString(note, font, Brushes.DimGray, plate.Left + 8f, plate.Top + 5f);
	}

	private static bool TrySave(Bitmap image, string path, List<string> log)
	{
		try
		{
			image.Save(path, ImageFormat.Png);
			return true;
		}
		catch (Exception ex)
		{
			log.Add("save ERROR " + path + ": " + ex.Message);
			return false;
		}
	}

	private static string[] BuildFakeTranslations(OcrOutcome outcome)
	{
		string[] pool = new string[]
		{
			"Learn one new skill every day",
			"Copy the text from the image",
			"Command A Shot OCR preview",
			"The experience must feel like WeChat",
			"Extract text right on the screenshot",
			"Fast, light and inline"
		};
		string[] result = new string[outcome.Blocks.Count];
		for (int i = 0; i < result.Length; i++)
		{
			result[i] = pool[i % pool.Length];
		}
		return result;
	}

	private static OcrOutcome CreateFakeOutcome(Rectangle pixelRect, string note)
	{
		List<OcrTextBlock> blocks = new List<OcrTextBlock>();
		string[] texts = new string[5] { "每天学一个新技能", "复制图片上的文字", "Command A Shot OCR preview", "体验要和微信一样", "The experience must feel like WeChat" };
		float top = 30f;
		float lineHeight = 46f;
		for (int i = 0; i < texts.Length; i++)
		{
			float y = top + i * (lineHeight + 18f);
			if (y + lineHeight > pixelRect.Height - 16f)
			{
				break;
			}
			float width = Math.Min(pixelRect.Width - 56f, (i >= 2 && i != 3) ? 420f : 360f);
			RectangleF box = new RectangleF(28f, y, width, lineHeight);
			blocks.Add(new OcrTextBlock("F" + (i + 1).ToString("000"), texts[i], box, Array.Empty<OcrWordBox>()));
		}
		return new OcrOutcome(string.Join(Environment.NewLine, blocks.Select((OcrTextBlock b) => b.Text)), "fake", 0L, blocks);
	}

	private static Bitmap CreateSynthetic(out RectangleF selection, out Rectangle pixelRect)
	{
		Bitmap bitmap = new Bitmap(CanvasWidth, CanvasHeight, PixelFormat.Format32bppPArgb);
		using Graphics graphics = Graphics.FromImage(bitmap);
		graphics.SmoothingMode = SmoothingMode.AntiAlias;
		graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
		graphics.Clear(Color.FromArgb(236, 239, 241));
		using (SolidBrush brush = new SolidBrush(Color.White))
		{
			graphics.FillRectangle(brush, 40f, 40f, CanvasWidth - 80, CanvasHeight - 80);
		}
		using (SolidBrush brush2 = new SolidBrush(Color.FromArgb(247, 248, 249)))
		{
			graphics.FillRectangle(brush2, 40f, 40f, CanvasWidth - 80, 52f);
		}
		using (Pen pen = new Pen(Color.FromArgb(228, 230, 232), 1f))
		{
			graphics.DrawLine(pen, 40f, 92f, CanvasWidth - 40f, 92f);
		}
		using (Font font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold, GraphicsUnit.Pixel))
		{
			graphics.DrawString("Command A Shot · OCR 预览（合成图，未截屏、未联网）", font, Brushes.Gray, 60f, 58f);
		}
		selection = new RectangleF(70f, 150f, 640f, 500f);
		using (SolidBrush brush3 = new SolidBrush(Color.FromArgb(250, 250, 251)))
		{
			graphics.FillRectangle(brush3, selection);
		}
		using (Pen pen2 = new Pen(Color.FromArgb(232, 234, 236), 1f))
		{
			graphics.DrawRectangle(pen2, selection.X, selection.Y, selection.Width, selection.Height);
		}
		using Font cn = new Font("Microsoft YaHei UI", 27f, FontStyle.Regular, GraphicsUnit.Pixel);
		using Font en = new Font("Microsoft YaHei UI", 21f, FontStyle.Regular, GraphicsUnit.Pixel);
		using SolidBrush ink = new SolidBrush(Color.FromArgb(34, 34, 34));
		using SolidBrush gray = new SolidBrush(Color.FromArgb(90, 90, 90));
		float left = selection.Left + 50f;
		float top = selection.Top + 46f;
		graphics.DrawString("每天学一个新技能", cn, ink, left, top);
		graphics.DrawString("复制图片上的文字", cn, ink, left, top + 72f);
		graphics.DrawString("Command A Shot OCR preview", en, ink, left, top + 152f);
		graphics.DrawString("体验要和微信一样", cn, ink, left, top + 200f);
		graphics.DrawString("The experience must feel like WeChat", en, gray, left, top + 280f);
		pixelRect = Rectangle.Round(selection);
		return bitmap;
	}

	private static string ResolveOutput(string[] args)
	{
		int index = Array.FindIndex(args, (string arg) => arg.Equals("--ocr-preview", StringComparison.OrdinalIgnoreCase));
		if (index >= 0 && args.Length > index + 1 && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
		{
			return ResolvePathArgument(args[index + 1]);
		}
		string? inline = args.FirstOrDefault((string arg) => arg.StartsWith("--ocr-preview=", StringComparison.OrdinalIgnoreCase));
		if (inline != null)
		{
			return ResolvePathArgument(inline.Substring("--ocr-preview=".Length));
		}
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CommandAShot", "ocr-result.png");
	}

	private static string ResolvePathArgument(string value)
	{
		string full = Path.GetFullPath(value);
		if (Directory.Exists(full) || value.EndsWith("\\", StringComparison.Ordinal) || value.EndsWith("/", StringComparison.Ordinal))
		{
			return Path.Combine(full, "ocr-result.png");
		}
		string extension = Path.GetExtension(full);
		if (string.IsNullOrEmpty(extension))
		{
			return Path.Combine(full, "ocr-result.png");
		}
		return full;
	}
}

