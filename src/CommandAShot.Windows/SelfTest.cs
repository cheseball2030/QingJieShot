using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CommandAShot.Core;

namespace CommandAShot.Windows;

internal static class SelfTest
{
	private sealed record TestResult(string Name, bool? Ok, long Ms, string Detail);

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase
	};

	public static async Task<int> RunAsync(string[] args)
	{
		string path = ResolvePath(args);
		List<TestResult> results = new List<TestResult>();
		try
		{
			AppSettings settings = new SettingsStore().Load();
			await Run(results, "hotkey", () => Task.FromResult(TestHotkey()));
			await Run(results, "fileAcl", () => Task.FromResult(TestFileAcl()));
			await Run(results, "clipboardFormats", () => Task.FromResult(TestClipboardFormats()));
			await Run(results, "settings", () => Task.FromResult(TestSettings(settings)));
			await Run(results, "ui", () => Task.FromResult(TestUi()));
			await Run(results, "forms", () => Task.FromResult(TestForms()));
			await Run(results, "overlay", () => Task.FromResult(TestOverlay()));
			await Run(results, "captureTools", () => Task.FromResult(OverlayForm.CheckCaptureAssist()));
			await Run(results, "render", () => Task.FromResult(TestRender()));
			await Run(results, "ocr", () => TestOcrAsync(settings));
			if (ChromeTranslation.Available)
				await Run(results, "offlineTranslation", TestTranslationAsync);
			else
				results.Add(new TestResult("offlineTranslation", null, 0L, "skipped: no compatible local language pack"));
			results.Add(new TestResult("screenCapture", null, 0L, "skipped: would capture the user's screen; use the UI test"));
			results.Add(new TestResult("deepSeek", null, 0L, "skipped: no key/network test by design"));
			int value = results.Count((TestResult result) => result.Ok.GetValueOrDefault());
			int num = results.Count((TestResult result) => result.Ok == false);
			int value2 = results.Count((TestResult result) => !result.Ok.HasValue);
			using Process process = Process.GetCurrentProcess();
			var value3 = new
			{
				app = "Command A Shot Windows",
				version = (typeof(SelfTest).Assembly.GetName().Version?.ToString() ?? "unknown"),
				time = DateTimeOffset.Now.ToString("O"),
				os = RuntimeInformation.OSDescription,
				arch = RuntimeInformation.OSArchitecture,
				admin = Diagnostics.IsAdministrator(),
				tests = results,
				workingSetMB = process.WorkingSet64 / 1024 / 1024,
				gcHeapMB = GC.GetTotalMemory(forceFullCollection: false) / 1024 / 1024
			};
			Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
			File.WriteAllText(path, JsonSerializer.Serialize(value3, JsonOptions), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			if (!args.Contains("--quiet")) MessageBox.Show($"自检完成：通过 {value}，失败 {num}，跳过 {value2}\n\n{path}\n\n" + "报告不含截图、剪贴板内容或 API Key。", "Command A Shot 自检", MessageBoxButtons.OK, (num == 0) ? MessageBoxIcon.Asterisk : MessageBoxIcon.Exclamation);
			return (num != 0) ? 1 : 0;
		}
		catch (Exception ex)
		{
			if (!args.Contains("--quiet")) MessageBox.Show("自检无法完成：" + ex.Message + "\n\n目标路径：\n" + path, "Command A Shot 自检", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			return 1;
		}
	}

	private static async Task Run(List<TestResult> results, string name, Func<Task<string>> action)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		try
		{
			string detail = await action();
			results.Add(new TestResult(name, true, stopwatch.ElapsedMilliseconds, detail));
		}
		catch (Exception ex)
		{
			results.Add(new TestResult(name, false, stopwatch.ElapsedMilliseconds, ex.GetType().Name + ": " + Trim(ex.Message)));
		}
	}

	private static string TestHotkey()
	{
		Keys[] array = new Keys[3]
		{
			Keys.F24 | Keys.Shift | Keys.Control | Keys.Alt,
			Keys.F23 | Keys.Shift | Keys.Control | Keys.Alt,
			Keys.F22 | Keys.Shift | Keys.Control | Keys.Alt
		};
		using HotkeyWindow hotkeyWindow = new HotkeyWindow();
		Keys[] array2 = array;
		foreach (Keys keys in array2)
		{
			if (hotkeyWindow.Register(keys))
			{
				hotkeyWindow.Unregister();
				return HotkeyText.Format(keys);
			}
		}
		throw new InvalidOperationException("无法注册任何测试热键（可能被其他程序占用）");
	}

	private static string TestUi()
	{
		using var toolbarControl = new ToolbarControl();
		toolbarControl.Size = toolbarControl.Fit(120, 620);
		toolbarControl.CreateControl();
		toolbarControl.PerformLayout();
		Button[] array = AllButtons(toolbarControl).ToArray();
		if (array.Length < 19 || !array.Any(b => b.AccessibleName?.StartsWith("翻译") == true))
		{
			throw new InvalidOperationException($"toolbar has only {array.Length} buttons");
		}
		Button[] array2 = array;
		foreach (Button button in array2)
		{
			Rectangle bounds = button.Bounds;
			if (bounds.Left < 0 || bounds.Top < 0 || bounds.Right > toolbarControl.Width + 1 || bounds.Bottom > toolbarControl.Height + 1)
			{
				throw new InvalidOperationException($"toolbar button '{button.Text}' out of bounds: {bounds}");
			}
		}
		toolbarControl.SetSelectedTool(DrawingTool.Mosaic);
		toolbarControl.SetColor(ToolbarControl.Palette[3], 3);
		toolbarControl.SetWidth(8f);
		toolbarControl.UpdateHistory(canUndo: true, canRedo: true);
		toolbarControl.ShowHint("self-test");
		return $"buttons={array.Length}; layout=ok";
	}

	private static IEnumerable<Button> AllButtons(Control root)
	{
		foreach (Control child in root.Controls)
		{
			if (child is Button button)
			{
				yield return button;
			}
			foreach (Button item in AllButtons(child))
			{
				yield return item;
			}
		}
	}

	private static string TestForms()
	{
		using var settings = new SettingsForm(new AppSettings(), Array.Empty<OcrLanguage>(), _ => { });
		using var cloud = new OpenRouterSettingsForm(new AppSettings(), _ => { });
		using var pin = new PinnedImageForm(new Bitmap(120, 60), new Point(10, 20));
		using var editor = new OcrCopyEditor("第一行\n第二行", SystemFonts.MessageBoxFont!, _ => false);
		if (pin.ClientSize != new Size(120, 60) || !pin.TopMost || editor.Lines.Length != 2)
			throw new InvalidOperationException("贴图尺寸、置顶或识别文字编辑框异常");
		return "SettingsForm, OpenRouterSettingsForm, PinnedImageForm, OcrCopyEditor";
	}

	private static string TestOverlay()
	{
		Screen[] allScreens = Screen.AllScreens;
		if (allScreens.Length == 0)
		{
			throw new InvalidOperationException("no screen available");
		}
		Screen screen = Screen.PrimaryScreen ?? allScreens[0];
		using Bitmap bitmap = new Bitmap(1200, 800, PixelFormat.Format32bppPArgb);
		using (Graphics graphics = Graphics.FromImage(bitmap))
		{
			graphics.Clear(Color.White);
		}
		using OverlayForm overlayForm = new OverlayForm(bitmap, screen, new AppSettings(), delegate
		{
		}, delegate
		{
		});
		overlayForm.Document.Selection = new RectangleF(100f, 100f, 400f, 300f);
		Rectangle pixelRect = overlayForm.Document.PixelRect;
		if (pixelRect.Width != 400 || pixelRect.Height != 300)
		{
			throw new InvalidOperationException($"unexpected overlay pixels: {pixelRect}");
		}
		return "OverlayForm=ok; selection=400x300";
	}

	private static string TestRender()
	{
		using Bitmap bitmap = new Bitmap(1920, 1080, PixelFormat.Format32bppPArgb);
		using (Graphics graphics = Graphics.FromImage(bitmap))
		{
			graphics.Clear(Color.White);
			using SolidBrush brush = new SolidBrush(Color.LightBlue);
			graphics.FillRectangle(brush, 0, 0, 960, 540);
			graphics.FillEllipse(Brushes.Orange, 960, 540, 600, 320);
			using Font font = new Font("Segoe UI", 40f, FontStyle.Bold);
			graphics.DrawString("Synthetic render test", font, Brushes.Black, 100f, 100f);
		}
		ScreenshotDocument screenshotDocument = new ScreenshotDocument(new SizeF(1920f, 1080f), new SizeF(1920f, 1080f))
		{
			Selection = new RectangleF(100f, 100f, 1400f, 800f)
		};
		screenshotDocument.Marks.Add(new Mark
		{
			Tool = DrawingTool.Pen,
			Points = new List<PointF>
			{
				new PointF(160f, 220f),
				new PointF(400f, 260f),
				new PointF(700f, 210f)
			},
			Color = Color.Red,
			Width = 6f
		});
		screenshotDocument.Marks.Add(new Mark
		{
			Tool = DrawingTool.Rectangle,
			Points = new List<PointF>
			{
				new PointF(300f, 400f),
				new PointF(900f, 700f)
			},
			Color = Color.Blue,
			Width = 5f
		});
		screenshotDocument.Marks.Add(new Mark
		{
			Tool = DrawingTool.Arrow,
			Points = new List<PointF>
			{
				new PointF(800f, 500f),
				new PointF(1300f, 350f)
			},
			Color = Color.Purple,
			Width = 6f
		});
		screenshotDocument.Marks.Add(new Mark
		{
			Tool = DrawingTool.Arrow,
			Points = new List<PointF>
			{
				new PointF(1400f, 500f),
				new PointF(1403f, 500f)
			},
			Color = Color.Orange,
			Width = 18f
		});
		screenshotDocument.Marks.Add(new Mark
		{
			Tool = DrawingTool.Cover,
			Points = new List<PointF>
			{
				new PointF(1000f, 620f),
				new PointF(1280f, 760f)
			},
			Color = Color.Black,
			Width = 20f
		});
		screenshotDocument.Marks.Add(new Mark
		{
			Tool = DrawingTool.Mosaic,
			Points = new List<PointF>
			{
				new PointF(900f, 250f),
				new PointF(1350f, 300f)
			},
			Color = Color.Yellow,
			Width = 32f
		});
		Stopwatch stopwatch = Stopwatch.StartNew();
		using Bitmap mosaic = AnnotationRenderer.CreateMosaic(bitmap);
		long elapsedMilliseconds = stopwatch.ElapsedMilliseconds;
		stopwatch.Restart();
		using Bitmap bitmap2 = AnnotationRenderer.RenderSelection(bitmap, screenshotDocument, mosaic);
		stopwatch.Stop();
		if (bitmap2.Width != 1400 || bitmap2.Height != 800)
		{
			throw new InvalidOperationException($"unexpected render size {bitmap2.Width}x{bitmap2.Height}");
		}
		// Test the actual OCR overlay with local fixtures. No screen capture, API request or credential lookup.
		using var source = new Bitmap(1280, 720);
		using (var g = Graphics.FromImage(source)) g.Clear(Color.White);
		using var form = new OverlayForm(source, Screen.PrimaryScreen!, new AppSettings(), _ => { }, _ => { });
		form.Bounds = new Rectangle(Point.Empty, source.Size);
		var selection = new Rectangle(72, 90, 400, 250);
		var box = new Rectangle(30, 40, 180, 36);
		var block = new OcrTextBlock("L001", "Hello", box, new[] { new OcrWordBox("Hello", box) });
		var outcome = new OcrOutcome(block.Text, "en", 0, new[] { block });
		form.PrepareOcrPreviewDemo(selection, outcome, selection, null, new[] { "你好" }, true, "已翻译");
		using var rendered = new Bitmap(source.Width, source.Height);
		using (var g = Graphics.FromImage(rendered)) form.RenderTo(g);
		box.Offset(selection.Location);
		bool hasInk = false;
		for (int y = box.Top; y < box.Bottom && !hasInk; y++)
		for (int x = box.Left; x < box.Right; x++)
			if (rendered.GetPixel(x, y).R < 128) { hasInk = true; break; }
		if (!hasInk || rendered.GetPixel(box.Left, box.Bottom + 10).R != 255)
			throw new InvalidOperationException("原位翻译没有在预期的文字区域绘制");
		return $"mosaicMs={elapsedMilliseconds}; renderMs={stopwatch.ElapsedMilliseconds}; size=1400x800; overlay=ok";
	}

	private static async Task<string> TestOcrAsync(AppSettings settings)
	{
		using Bitmap bitmap = new Bitmap(900, 260, PixelFormat.Format32bppPArgb);
		using (Graphics graphics = Graphics.FromImage(bitmap))
		{
			graphics.Clear(Color.White);
			graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
			using Font font = new Font("Segoe UI", 44f, FontStyle.Bold);
			graphics.DrawString("Hello OCR 123", font, Brushes.Black, 30f, 80f);
		}
		OcrOutcome ocrOutcome = await OcrService.RecognizeAsync(bitmap, settings.OcrLanguageTag, CancellationToken.None);
		string text = OcrTextNormalizer.Normalize(ocrOutcome.Text);
		if (string.IsNullOrWhiteSpace(text))
		{
			throw new InvalidOperationException("OCR 未返回文字");
		}
		if (!text.Contains("Hello", StringComparison.OrdinalIgnoreCase) && !text.Contains("123", StringComparison.Ordinal))
		{
			throw new InvalidOperationException("OCR 返回文字但未识别出测试字符串");
		}
		if (ocrOutcome.Blocks.Count == 0)
		{
			throw new InvalidOperationException("OCR 未返回 OcrWord 坐标块");
		}
		if (ocrOutcome.Blocks.Select((OcrTextBlock block) => block.Id).Distinct().Count() != ocrOutcome.Blocks.Count)
		{
			throw new InvalidOperationException("OCR 文字块 ID 重复");
		}
		foreach (OcrTextBlock block in ocrOutcome.Blocks)
		{
			if (block.Words.Count == 0 || block.Bounds.Width < 2f || block.Bounds.Height < 2f || block.Bounds.Left < 0f || block.Bounds.Top < 0f || block.Bounds.Right > (float)(bitmap.Width + 1) || block.Bounds.Bottom > (float)(bitmap.Height + 1))
			{
				throw new InvalidOperationException("OCR 文字块坐标越界或没有词框");
			}
		}
		int value = ocrOutcome.Blocks.Sum((OcrTextBlock block) => block.Words.Count);
		using (Bitmap bitmap2 = OcrDebugRenderer.Render(bitmap, ocrOutcome.Blocks))
		{
			if (bitmap2.Width != bitmap.Width || bitmap2.Height != bitmap.Height)
			{
				throw new InvalidOperationException("OCR 调试图尺寸错误");
			}
		}
		return $"lang={ocrOutcome.LanguageTag}; chars={text.Length}; blocks={ocrOutcome.Blocks.Count}; words={value}; ocrMs={ocrOutcome.ElapsedMs}";
	}

	private static async Task<string> TestTranslationAsync()
	{
		foreach (string text in new[] { "Open settings", "打开设置" })
		{
			var input = new[] { new TranslationInput("L001", text) };
			var target = TranslationTargets.Resolve("zh", true, input);
			var output = await ChromeTranslation.TranslateBlocksAsync(input, target, CancellationToken.None);
			if (!output.TryGetValue("L001", out string? translated) ||
				(target.Id == "zh" ? !translated.Contains("设置") : !translated.Contains("settings", StringComparison.OrdinalIgnoreCase)))
				throw new InvalidOperationException("本地中英互译未返回预期文字。");
		}
		return "en ↔ zh, local worker, no network";
	}

	private static string TestFileAcl()
	{
		string text = Path.Combine(Path.GetTempPath(), "CommandAShotSelfTest-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(text);
		try
		{
			string text2 = Path.Combine(text, "acl.png");
			using Bitmap image = new Bitmap(64, 64, PixelFormat.Format32bppPArgb);
			using (Graphics graphics = Graphics.FromImage(image))
			{
				graphics.Clear(Color.Teal);
			}
			bool flag = SecureFile.WritePng(text2, image);
			FileSecurity accessControl = new FileInfo(text2).GetAccessControl();
			bool areAccessRulesProtected = accessControl.AreAccessRulesProtected;
			bool flag2 = false;
			foreach (FileSystemAccessRule accessRule in accessControl.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
			{
				if (accessRule.IdentityReference is SecurityIdentifier securityIdentifier && (securityIdentifier.IsWellKnown(WellKnownSidType.WorldSid) || securityIdentifier.IsWellKnown(WellKnownSidType.BuiltinUsersSid)))
				{
					flag2 = true;
				}
			}
			if (!flag || !areAccessRulesProtected || flag2)
			{
				throw new InvalidOperationException($"hardened={flag}; protected={areAccessRulesProtected}; broadRule={flag2}");
			}
			return "owner-only ACL";
		}
		finally
		{
			try
			{
				Directory.Delete(text, recursive: true);
			}
			catch (Exception)
			{
			}
		}
	}

	private static string TestClipboardFormats()
	{
		using (Bitmap bitmap = new Bitmap(32, 32, PixelFormat.Format32bppPArgb))
		{
			using MemoryStream memoryStream = new MemoryStream();
			bitmap.Save(memoryStream, ImageFormat.Png);
			DataObject dataObject = ClipboardService.BuildImageData(bitmap, memoryStream.ToArray());
			DataObject dataObject2 = ClipboardService.BuildTextData("synthetic self-test");
			string[] formats2 = dataObject.GetFormats();
			string[] formats3 = dataObject2.GetFormats();
			if (!Has(formats2, "PNG") || !Has(formats2, DataFormats.Dib) || !Has(formats2, "CanIncludeInClipboardHistory") || !Has(formats2, "CanUploadToCloudClipboard") || !Has(formats2, "ExcludeClipboardContentFromMonitorProcessing"))
			{
				throw new InvalidOperationException("image clipboard data formats incomplete");
			}
			if (!Has(formats3, DataFormats.UnicodeText) || !Has(formats3, "CanIncludeInClipboardHistory"))
			{
				throw new InvalidOperationException("text clipboard privacy formats incomplete");
			}
			return "PNG+DIB+history/cloud opt-out; text privacy formats";
		}
		static bool Has(IEnumerable<string> formats, string name)
		{
			string name2 = name;
			return formats.Any((string format) => string.Equals(format, name2, StringComparison.OrdinalIgnoreCase));
		}
	}

	private static string TestSettings(AppSettings settings)
	{
		if (!HotkeyText.TryParse(settings.Hotkey, out var keys))
		{
			throw new InvalidOperationException("设置中的快捷键无法解析");
		}
		return $"hotkey={HotkeyText.Format(keys)}; ocr={settings.OcrLanguageTag ?? "auto"}; target={settings.TargetLanguage}; consent={settings.DeepSeekConsent}";
	}

	private static string ResolvePath(string[] args)
	{
		int num = Array.FindIndex(args, (string arg) => arg.Equals("--self-test", StringComparison.OrdinalIgnoreCase));
		if (num >= 0 && num + 1 < args.Length && !args[num + 1].StartsWith("--", StringComparison.Ordinal))
		{
			return Path.GetFullPath(args[num + 1]);
		}
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CommandAShot", "self-test.json");
	}

	private static string Trim(string? value)
	{
		if (string.IsNullOrEmpty(value))
		{
			return string.Empty;
		}
		string text = value.Replace('\r', ' ').Replace('\n', ' ');
		if (text.Length <= 180)
		{
			return text;
		}
		return text.Substring(0, 180);
	}
}
