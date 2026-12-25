using System.Reflection;
using CommandAShot.Core;
using CommandAShot.Windows;

internal static class Program
{
	private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

	private static void Call(object target, string method, params object[] args) =>
		(target.GetType().GetMethod(method, Instance) ?? throw new MissingMethodException(method)).Invoke(target, args);

	private static void Check(bool condition, string label)
	{
		if (!condition) throw new InvalidOperationException(label);
		Console.WriteLine($"OK  {label}");
	}

	[STAThread]
	public static void Main(string[] args)
	{
		if (args.Length == 1 && args[0] == "--translate-local")
		{
			var worker = typeof(OverlayForm).Assembly.GetType("CommandAShot.Windows.ChromeTranslation", true)!;
			Environment.ExitCode = (int)worker.GetMethod("RunWorker", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
			return;
		}
		ApplicationConfiguration.Initialize();
		using var toolbar = new ToolbarControl();
		var buttons = toolbar.Controls.OfType<Button>().ToArray();
		var ocr = buttons.Single(b => b.AccessibleName?.StartsWith("提取文字") == true);
		var translate = buttons.Single(b => b.AccessibleName?.StartsWith("翻译") == true);
		foreach (var (dpi, available) in new[] { (96, 1184), (120, 1184), (144, 1184), (192, 1800), (192, 960), (144, 620), (96, 440) })
		{
			toolbar.Size = toolbar.Fit(dpi, available);
			string test = $"{dpi} DPI / {available} px";
			Check(toolbar.Width <= available && buttons.Length >= 19 && buttons.All(b => b.Width > 0 && b.Height > 0 &&
				toolbar.ClientRectangle.Contains(b.Bounds) && !string.IsNullOrEmpty(b.AccessibleName) &&
				!buttons.Any(other => other != b && b.Bounds.IntersectsWith(other.Bounds))), $"工具栏布局 {test}");
			using var image = new Bitmap(toolbar.Width, toolbar.Height);
			toolbar.DrawToBitmap(image, toolbar.ClientRectangle);
			Check(buttons.All(b => HasInk(image, b.Bounds)), $"工具栏图标 {test}");
			bool InkIn(int start, int end) => HasInk(image, Rectangle.FromLTRB(translate.Left + start * translate.Width / 66,
				translate.Top, translate.Left + end * translate.Width / 66, translate.Bottom));
			Check(translate.Left == ocr.Right && translate.Top == ocr.Top && InkIn(4, 28) && InkIn(33, 44)
				&& InkIn(47, 59) && !InkIn(62, 66), $"翻译图标和两字紧邻提取文字，右侧留白 {test}");
		}
		int translations = 0, extractions = 0;
		toolbar.TranslateRequested += () => translations++;
		toolbar.OcrRequested += () => extractions++;
		Call(translate, "OnClick", EventArgs.Empty);
		Check(translations == 1 && extractions == 0, "翻译按钮独立触发一次");
		Call(ocr, "OnClick", EventArgs.Empty);
		Check(translations == 1 && extractions == 1, "提取文字按钮仍独立触发");
		string Target(string text, bool smart = true) => TranslationTargets.Resolve("zh", smart,
			new[] { new TranslationInput("one", text) }).Id;
		Check(Target("Open settings") == "zh" && Target("打开设置") == "en" && Target("打开设置", false) == "zh", "智能中英互译、手动指定目标");
		Check(Target("設定を保存") == "zh" && Target("设置 Ctrl+S 选项") == "en", "日语假名和含快捷键的中文");
		Check(new AppSettings().EffectiveProvider == "local" &&
			new AppSettings { TranslationProvider = "auto", MyMemoryConsent = true }.EffectiveProvider == "local" &&
			new AppSettings { TranslationProvider = "mymemory" }.EffectiveProvider == "mymemory", "默认和旧版自动设置保持离线，手选在线服务会保留");
		var localService = typeof(OverlayForm).Assembly.GetType("CommandAShot.Windows.ChromeTranslation", true)!;
		if ((bool)localService.GetProperty("Available", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!)
			CheckTranslation(args.FirstOrDefault());

		// Keep all forms hidden. No capture provider, clipboard operation, tray or network is invoked.
		using var source = new Bitmap(1400, 960);
		using (Graphics g = Graphics.FromImage(source)) g.Clear(Color.White);
		using var form = new OverlayForm(source, Screen.PrimaryScreen!, new AppSettings(), _ => { }, _ => { });
		form.Bounds = new Rectangle(0, 0, 1400, 960);
		bool Armed(OverlayForm overlay) => (bool)typeof(OverlayForm).GetProperty("QuickOcr", Instance)!.GetValue(overlay)!;
		Call(form, "HandleCaptureKey", Keys.T);
		Check(Armed(form), "先按 T 启用快速识字");
		Call(form, "HandleCaptureKey", Keys.F4);
		Check(!Armed(form), "F4 可取消快速识字");
		Call(form, "PreparePreview", new RectangleF(100, 130, 890, 580));
		Call(form, "RememberRegion");
		using (var nextImage = new Bitmap(1400, 960))
		using (var next = new OverlayForm(nextImage, Screen.PrimaryScreen!, new AppSettings(), _ => { }, _ => { }))
		{
			next.Bounds = form.Bounds;
			Call(next, "HandleCaptureKey", Keys.R);
			Check(next.Document.PixelRect == form.Document.PixelRect && next.Document.Marks.Count == 0, "恢复同屏上次选区，仅保留坐标");
			Call(next, "OnKeyDown", new KeyEventArgs(Keys.R));
			Check((DrawingTool)typeof(OverlayForm).GetField("_tool", Instance)!.GetValue(next)! == DrawingTool.Rectangle, "选中后 R 仍画矩形");
		}
		using (var image = new Bitmap(640, 320))
		using (var quick = new OverlayForm(image, Screen.PrimaryScreen!, new AppSettings(), _ => { }, _ => { }))
		{
			quick.Bounds = new Rectangle(Point.Empty, image.Size);
			using (var graphics = Graphics.FromImage(image))
			{
				graphics.Clear(Color.White);
				graphics.DrawString("Hello OCR 123", SystemFonts.DefaultFont, Brushes.Black, 22, 24);
			}
			Call(quick, "HandleCaptureKey", Keys.T);
			Call(quick, "HandleCaptureKey", Keys.Control | Keys.A);
			object controller = typeof(OverlayForm).GetField("_ocr", Instance)!.GetValue(quick)!;
			bool Active() => (bool)controller.GetType().GetProperty("IsActive", Instance)!.GetValue(controller)!;
			Check(Active() && quick.Document.PixelRect == quick.ClientRectangle, "快速识字选定后直接开始");
			Call(controller, "HandleKey", Keys.Escape);
			Check(!Armed(quick) && !Active(), "识别途中 Esc 退回普通选区");
		}
		var doc = form.Document;
		doc.Marks.Clear();
		Call(form, "SetTool", DrawingTool.Text);
		var point = new Point(210, 190);
		void Edit(string text, bool cancel = false)
		{
			Call(form, "StartText", point);
			var editor = form.Controls.OfType<TextBox>().Single();
			editor.Text = text;
			Call(form, "ApplyTextStyle", Color.DarkBlue, 32f);
			Call(form, "FinishText", cancel);
		}
		const string original = "你好，截图文字标注！\r\nEnglish text 0008";
		Edit(original);
		Check(doc.Marks.Single().Text == original, "输入多行中英文标注");
		Edit("修订文字");
		Check(doc.Marks.Single().Text == "修订文字", "点击修改已有标注");
		Call(form, "Undo");
		Check(doc.Marks.Single().Text == original, "撤销");
		Call(form, "Redo");
		Check(doc.Marks.Single().Text == "修订文字", "重做");
		Call(form, "Undo");
		using var output = (Bitmap)form.GetType().GetMethod("RenderOcrImage", Instance)!.Invoke(form, null)!;
		Check(output.Size == new Size(890, 580) && HasInk(output, new Rectangle(110, 60, 100, 36))
			&& HasInk(output, new Rectangle(110, 105, 100, 28)), "选区中的两行标注均已渲染");
		Check(!HasInk(source, new Rectangle(210, 190, 120, 90)), "标注未写入原始位图");
		doc.Marks.Add(new Mark
		{
			Tool = DrawingTool.Cover, Color = Color.Black,
			Points = { new PointF(200, 180), new PointF(700, 290) }
		});
		using (var redacted = (Bitmap)form.GetType().GetMethod("RenderOcrImage", Instance)!.Invoke(form, null)!)
			Check(redacted.GetPixel(130, 75).ToArgb() == Color.Black.ToArgb(), "文字识别输入保留实色遮盖");
		doc.Marks.RemoveAt(doc.Marks.Count - 1);
		for (int i = 0; i < 80; i++) Edit($"编辑 {i}");
		Call(form, "Undo");
		Check(doc.Marks.Single().Text == "编辑 78", "历史栈超过 60 步仍按正确顺序撤销");
		Edit("本次编辑不要保留", cancel: true);
		Check(doc.Marks.Single().Text == "编辑 78", "放弃编辑保留上次文字");

		var pinType = typeof(OverlayForm).Assembly.GetType("CommandAShot.Windows.PinnedImageForm", true)!;
		using var pin = (Form)Activator.CreateInstance(pinType, Instance, null,
			new object[] { new Bitmap(320, 180), new Point(-500, 200) }, null)!;
		Check(pin.Bounds == new Rectangle(-500, 200, 320, 180), "贴图负坐标");
		Call(pin, "Zoom", 2.0, new Point(120, 80));
		Check(pin.Bounds == new Rectangle(-620, 120, 640, 360), "滚轮缩放锚点");
		Call(pin, "ResetZoom");
		Check(pin.Size == new Size(320, 180), "贴图复位");
		var before = pin.Bounds;
		Call(pin, "ToggleThumbnail");
		Check(pin.Width < before.Width && pin.Height < before.Height, "缩成小图");
		Call(pin, "ToggleThumbnail");
		Check(pin.Bounds == before, "缩略图恢复原位置和大小");
		Call(pin, "ProcessCmdKey", new Message(), Keys.Right);
		Call(pin, "ProcessCmdKey", new Message(), Keys.Shift | Keys.Up);
		Check(pin.Left == before.Left + 1 && pin.Top == before.Top - 10, "贴图键盘微调");
	}

	private static void CheckTranslation(string? preview)
	{
		using var image = new Bitmap(1310, 800);
		using (var g = Graphics.FromImage(image))
		{
			g.Clear(Color.FromArgb(242, 245, 248));
			using var title = new Font("Segoe UI", 24, FontStyle.Bold);
			using var body = new Font("Segoe UI", 18);
			g.FillRectangle(Brushes.White, 84, 120, 596, 410);
			g.DrawString("Open settings", title, Brushes.Black, 145, 184);
			g.DrawString("Select a language", body, Brushes.Black, 146, 268);
			g.DrawString("Save changes", body, Brushes.Black, 146, 333);
		}
		using var form = new OverlayForm(image, Screen.PrimaryScreen!, new AppSettings { TranslationProvider = "local" }, _ => { }, _ => { });
		form.Bounds = new Rectangle(Point.Empty, image.Size);
		typeof(OverlayForm).GetProperty("ReadTranslationKey", Instance)!.SetValue(form,
			new Func<string,string?>(_ => throw new InvalidOperationException("No credential access allowed")));
		Call(form, "HandleCaptureKey", Keys.F);
		bool TranslateActive() => (bool)typeof(OverlayForm).GetProperty("QuickTranslate", Instance)!.GetValue(form)!;
		Check(TranslateActive(), "先按 F 可直接框选翻译");
		Call(form, "HandleCaptureKey", Keys.F);
		Check(!TranslateActive(), "再次按 F 取消");
		Call(form, "PreparePreview", new RectangleF(85, 121, 594, 408));
		form.Document.Marks.Clear();
		var translate = form.Controls.OfType<ToolbarControl>().Single().Controls.OfType<Button>()
			.Single(b => b.AccessibleName?.StartsWith("翻译") == true);
		Call(translate, "OnClick", EventArgs.Empty);
		var view = typeof(OverlayForm).GetField("_ocr", Instance)!.GetValue(form)!;
		T Field<T>(string name) => (T)view.GetType().GetField(name, Instance)!.GetValue(view)!;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		while (!Field<bool>("_showTranslated") && !Field<bool>("_badgeError") && timer.ElapsedMilliseconds < 15000)
		{
			Application.DoEvents();
			Thread.Sleep(10);
		}
		Check(Field<bool>("_showTranslated"), "点击翻译自动完成 OCR 及离线翻译 " + Field<string>("_statusBadge"));
		var lines = Field<string[]>("_translatedTexts");
		Check(lines.Length == 3 && lines[0].Contains("设置") && lines[1].Contains("语言") && lines[2].Contains("保存"), "三行译文与原位置对应");
		Console.WriteLine(string.Join(" | ", lines));
		if (preview != null)
		{
			using var canvas = new Bitmap(image.Width, image.Height);
			using var drawing = Graphics.FromImage(canvas);
			Call(form, "RenderTo", drawing);
			canvas.Save(preview, System.Drawing.Imaging.ImageFormat.Png);
		}
		Call(view, "HandleKey", Keys.F);
		Check(!Field<bool>("_showTranslated"), "F 返回原文");
		Call(view, "HandleKey", Keys.F);
		Check(Field<bool>("_showTranslated") && ReferenceEquals(lines, Field<string[]>("_translatedTexts")), "F 再次显示译文无需重译");
		Call(view, "HandleKey", Keys.Escape);
		Check(!TranslateActive(), "退出翻译清除快速翻译状态");
	}

	private static bool HasInk(Bitmap bitmap, Rectangle area)
	{
		for (int y = area.Top; y < area.Bottom; y++)
		for (int x = area.Left; x < area.Right; x++)
			if (bitmap.GetPixel(x, y).GetBrightness() < 0.85f) return true;
		return false;
	}
}
