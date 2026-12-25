using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CommandAShot.Core;

namespace CommandAShot.Windows;

/// <summary>
/// 截图内的文字提取、选取、复制和原位翻译。面板与图上行框同步。
/// </summary>
internal sealed class OcrOverlayController : IDisposable
{
	private enum OcrViewState
	{
		Off,
		Recognizing,
		Ready,
		Translating
	}

	private enum BarButtonKind
	{
		Copy,
		MergeCopy,
		Edit,
		Cloud,
		Translate,
		Toggle,
		Close
	}

	private sealed class BarButton
	{
		public BarButtonKind Kind;
		public string Text = string.Empty;
		public RectangleF Rect;
		public bool Primary;
		public bool Enabled = true;
	}

	// —— 微信 2026 配色（spec §1.6 / §3.3）——
	private static readonly Color WeChatGreen = Color.FromArgb(7, 193, 96);
	private static readonly Color WeChatGreenDark = Color.FromArgb(6, 173, 86);
	private static readonly Color SelectedRow = Color.FromArgb(232, 247, 238);
	private static readonly Color HoverRow = Color.FromArgb(247, 247, 247);
	private static readonly Color PanelWhite = Color.White;
	private static readonly Color PanelSeparator = Color.FromArgb(236, 236, 236);
	private static readonly Color PanelBorder = Color.FromArgb(230, 230, 230);
	private static readonly Color Ink = Color.FromArgb(26, 26, 26);
	private static readonly Color Muted = Color.FromArgb(102, 102, 102);
	private static readonly Color ErrorRed = Color.FromArgb(250, 81, 81);
	private static readonly Color ButtonBorder = Color.FromArgb(224, 224, 224);
	private static readonly Color TrackGray = Color.FromArgb(242, 242, 242);
	private static readonly Color SkeletonGray = Color.FromArgb(242, 242, 242);
	private static readonly Color ToastBg = Color.FromArgb(235, 58, 63, 68);

	// —— 100% DPI 规格（运行时乘 DeviceDpi/96）——
	private const float PanelWidthSpec = 368f;
	private const float PanelMinWidthSpec = 304f;
	private const float PanelGapSpec = 8f;
	private const float PanelStatusHSpec = 40f;
	private const float PanelFooterHSpec = 54f;
	private const float RowHeightSpec = 30f;
	private const float RowPadXSpec = 16f;
	private const float PanelPaddingSpec = 16f;
	private const float ToastHeightSpec = 36f;
	private const float ToastMaxWidthSpec = 420f;
	private const float ProgressHeightSpec = 3f;
	private const float ButtonHeightSpec = 32f;

	private OcrCopyEditor? _editor;
	private int[] _rowOffsets = Array.Empty<int>();
	private int _maxScroll;
	private PointF? _manualPosition;
	private PointF? _dragOffset;
	private float? _scrollGrab;
	private RectangleF _scrollThumb;

	private readonly OverlayForm _owner;

	private readonly OcrTextView _view = new OcrTextView();

	private readonly ContextMenuStrip _contextMenu;

	private readonly System.Windows.Forms.Timer _animationTimer;

	private OcrViewState _state;

	private RectangleF _selection;

	private Rectangle _pixelRect;

	private readonly List<OcrHotspotLine> _lines = new List<OcrHotspotLine>();

	private string[]? _translatedTexts;

	private Bitmap? _crop;

	private Bitmap? _sampleSource;

	private bool _ownSampleSource;


	private bool _showTranslated;

	private string _statusTitle = "识别文字";

	private string _statusBadge = string.Empty;

	private bool _badgeError;

	private bool _badgeCloud;

	private string _toast = string.Empty;

	private long _toastUntilTicks;

	private int _animationPhase;

	private CancellationTokenSource? _cts;

	private static readonly Lazy<DeepSeekClient> Paid = new(() => new DeepSeekClient());
	private static readonly Lazy<DeepSeekClient> Free = new(DeepSeekClient.CreateFree);
	private static readonly Lazy<MyMemoryClient> Keyless = new(() => new MyMemoryClient());


	private bool _dragging;

	private bool _draggingInPanel;

	private int _dragAnchor;

	private int _hoverLine = -1;

	private int _hoverButton = -1;

	private int _scroll;

	private float _panelWidth;

	private float _panelHeight;

	private RectangleF _panelRect;

	private RectangleF _statusRect;

	private RectangleF _listRect;

	private RectangleF _footerRect;

	private string _layoutKey = string.Empty;

	private readonly List<BarButton> _buttons = new List<BarButton>();

	private Font _titleFont;

	private Font _badgeFont;

	private Font _rowFont;

	private Font _buttonFont;

	private Font _toastFont;

	private int _fontDpi = -1;

	private bool _disposed;

	public bool IsActive => _state != OcrViewState.Off;

	public OcrOverlayController(OverlayForm owner)
	{
		_owner = owner;
		_contextMenu = new ContextMenuStrip
		{
			ShowImageMargin = false,
			Font = CreateUiFont(13f, FontStyle.Regular)
		};
		var copy = _contextMenu.Items.Add("复制文字    Ctrl+C", null, delegate { CopyText(); });
		var merge = _contextMenu.Items.Add("合并复制    Ctrl+Shift+C", null, delegate { CopyText(true); });
		var edit = _contextMenu.Items.Add("选字编辑    Ctrl+E", null, delegate { ToggleEditor(); });
		var select = _contextMenu.Items.Add("全选    Ctrl+A", null, delegate
		{
			SelectAll();
			_owner.InvalidateAll();
		});
		var translate = _contextMenu.Items.Add("翻译", null, delegate { _ = TranslateAsync(); });
		var cloud = _contextMenu.Items.Add("用云端重新识别（上传选区）", null, delegate { RetryCloud(); });
		_contextMenu.Opening += (_, _) =>
		{
			bool ready = _state == OcrViewState.Ready && _lines.Count > 0;
			copy.Enabled = merge.Enabled = select.Enabled = _lines.Count > 0;
			edit.Enabled = ready;
			edit.Text = _editor == null ? "选字编辑    Ctrl+E" : "返回结果    Esc";
			translate.Enabled = ready && _editor == null;
			translate.Text = _translatedTexts == null ? "翻译    F" : _showTranslated ? "查看原文    F" : "查看译文    F";
			cloud.Visible = IsCloudOcrEnabled() && _editor == null;
			cloud.Enabled = _state == OcrViewState.Ready && _crop != null;
		};
		_contextMenu.Items.Add(new ToolStripSeparator());
		_contextMenu.Items.Add("关闭识别视图", null, delegate { ExitOcr(); });
		_animationTimer = new System.Windows.Forms.Timer
		{
			Interval = 120
		};
		_animationTimer.Tick += OnAnimationTick;
		_titleFont = CreateUiFont(13f, FontStyle.Bold);
		_badgeFont = CreateUiFont(12f, FontStyle.Regular);
		_rowFont = CreateUiFont(13.5f, FontStyle.Regular);
		_buttonFont = CreateUiFont(13f, FontStyle.Bold);
		_toastFont = CreateUiFont(13f, FontStyle.Regular);
	}

	// ————————————————————————— 尺寸 / 字体 —————————————————————————

	private int S(float specPixels)
	{
		int dpi = _owner.DeviceDpi;
		if (dpi <= 0)
		{
			dpi = 96;
		}
		return Math.Max(1, (int)Math.Round(specPixels * dpi / 96.0));
	}

	private static Font CreateUiFont(float pixels, FontStyle style)
	{
		try
		{
			return new Font("Microsoft YaHei UI", pixels, style, GraphicsUnit.Pixel);
		}
		catch (ArgumentException)
		{
			return new Font("Segoe UI", pixels, style, GraphicsUnit.Pixel);
		}
	}

	private void EnsureFonts()
	{
		int dpi = _owner.DeviceDpi;
		if (dpi <= 0)
		{
			dpi = 96;
		}
		if (dpi == _fontDpi)
		{
			return;
		}
		_fontDpi = dpi;
		float scale = dpi / 96f;
		_titleFont.Dispose();
		_badgeFont.Dispose();
		_rowFont.Dispose();
		_buttonFont.Dispose();
		_toastFont.Dispose();
		_titleFont = CreateUiFont(13f * scale, FontStyle.Bold);
		_badgeFont = CreateUiFont(12f * scale, FontStyle.Regular);
		_rowFont = CreateUiFont(13.5f * scale, FontStyle.Regular);
		_buttonFont = CreateUiFont(13f * scale, FontStyle.Bold);
		_toastFont = CreateUiFont(13f * scale, FontStyle.Regular);
	}

	// ————————————————————————— 生命周期 —————————————————————————

	public void StartOcr(bool translate)
	{
		if (_state != OcrViewState.Off || !_owner.HasSelection)
		{
			return;
		}
		Rectangle pixelRect = _owner.Document.PixelRect;
		if (pixelRect.Width <= 0 || pixelRect.Height <= 0)
		{
			return;
		}
		ResetSessionState();
		_selection = _owner.Document.Selection;
		_pixelRect = pixelRect;
		_state = OcrViewState.Recognizing;
		_statusTitle = "识别文字";
		_statusBadge = "识别中…";
		_badgeError = false;
		_badgeCloud = false;
		_toast = string.Empty;
		_owner.SetOcrViewActive(true);
		try
		{
			_crop = _owner.RenderOcrImage();
		}
		catch (Exception ex)
		{
			SetError("识别失败：" + ex.Message);
			return;
		}

		_cts = new CancellationTokenSource();
		StartTimer();
		_owner.InvalidateAll();
		_ = RecognizeAsync(_crop, _cts.Token, translate: translate);
	}

	public void ExitOcr()
	{
		if (_state == OcrViewState.Off)
		{
			return;
		}
		_state = OcrViewState.Off;
		_cts?.Cancel();
		ResetSessionState();
		_owner.SetMouseCapture(false);
		_owner.SetOcrViewActive(false);
		_owner.InvalidateAll();
		CleanupSession();
		StopTimerIfIdle();
	}

	private void ResetSessionState()
	{
		CancelPanelInteraction();
		_manualPosition = null;
		_dragging = false;
		_draggingInPanel = false;
		_hoverLine = -1;
		_hoverButton = -1;
		_scroll = 0;
		_showTranslated = false;
		_translatedTexts = null;
		_lines.Clear();
		_view.Clear();
		if (_ownSampleSource)
		{
			_sampleSource?.Dispose();
		}
		_sampleSource = null;
		_ownSampleSource = false;
		_panelRect = RectangleF.Empty;
		_layoutKey = string.Empty;
		_buttons.Clear();
	}

	private void CleanupSession()
	{
		_cts?.Dispose();
		_cts = null;
		_crop?.Dispose();
		_crop = null;
	}

	private void SetError(string message)
	{
		_statusBadge = message;
		_badgeError = true;
		if (_state == OcrViewState.Recognizing || _state == OcrViewState.Translating)
		{
			_state = OcrViewState.Ready;
		}
		ShowToast(message);
	}

	private void ShowToast(string message)
	{
		_toast = message;
		_toastUntilTicks = DateTime.UtcNow.AddMilliseconds(2200).Ticks;
		StartTimer();
		_owner.InvalidateAll();
	}

	private void StartTimer()
	{
		if (!_animationTimer.Enabled)
		{
			_animationTimer.Start();
		}
	}

	private void StopTimerIfIdle()
	{
		bool loading = _state == OcrViewState.Recognizing || _state == OcrViewState.Translating;
		bool toastPending = _toast.Length > 0;
		if (!loading && !toastPending)
		{
			_animationTimer.Stop();
		}
	}

	private void OnAnimationTick(object? sender, EventArgs e)
	{
		bool dirty = false;
		if (_state == OcrViewState.Recognizing || _state == OcrViewState.Translating)
		{
			_animationPhase++;
			dirty = true;
		}
		if (_toast.Length > 0 && DateTime.UtcNow.Ticks >= _toastUntilTicks)
		{
			_toast = string.Empty;
			dirty = true;
		}
		if (dirty)
		{
			_owner.InvalidateAll();
		}
		StopTimerIfIdle();
	}

	// ————————————————————————— OCR —————————————————————————

	private bool IsCloudOcrEnabled() =>
		string.Equals(_owner.Settings.OcrProvider, "openrouter", StringComparison.OrdinalIgnoreCase);

	private void RetryCloud()
	{
		if (!IsCloudOcrEnabled() || _state != OcrViewState.Ready || _cts == null || _crop == null) return;
		CancelPanelInteraction();
		_state = OcrViewState.Recognizing;
		_statusBadge = "云端识别中…";
		_badgeError = false;
		_badgeCloud = true;
		StartTimer();
		_owner.InvalidateAll();
		_ = RecognizeAsync(_crop, _cts.Token, true);
	}

	private async Task RecognizeAsync(Bitmap crop, CancellationToken cancellationToken, bool cloud = false, bool translate = false)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		try
		{
			// The worker owns its pixels. Esc and rapid re-entry can safely release the UI copy.
			OcrOutcome outcome;
			using (var work = (Bitmap)crop.Clone())
				outcome = cloud
					? await RecognizeCloudAsync(work, cancellationToken)
					: await OcrService.RecognizeAsync(work, _owner.Settings.OcrLanguageTag, cancellationToken);
			if (cancellationToken.IsCancellationRequested || _disposed) return;
			if (string.IsNullOrWhiteSpace(outcome.Text) && outcome.Blocks.Count == 0)
			{
				SetError(cloud ? "云端未识别到文字" : "未识别到文字，请调整选区");
				return;
			}
			if (cloud) ResetSessionState();
			string source = cloud ? "云端" : outcome.LanguageTag == "PP-OCRv6" ? "本地" : "Windows";
			ApplyOutcome(outcome, source, stopwatch.ElapsedMilliseconds);
			if (translate && _lines.Count != 0 && !cancellationToken.IsCancellationRequested)
				await TranslateAsync();
		}
		catch (OperationCanceledException)
		{
			if (!cancellationToken.IsCancellationRequested && !_disposed) SetError("识别已取消或超时");
		}
		catch (Exception ex)
		{
			if (!cancellationToken.IsCancellationRequested && !_disposed)
				SetError((cloud ? "云端识别失败：" : "识别失败：") + ex.Message);
		}
		finally
		{
			if (!cancellationToken.IsCancellationRequested && !_disposed) StopTimerIfIdle();
		}
	}

	private async Task<OcrOutcome> RecognizeCloudAsync(Bitmap crop, CancellationToken cancellationToken)
	{
		string model = string.IsNullOrWhiteSpace(_owner.Settings.OpenRouterModel) ? "google/gemini-2.5-flash" : _owner.Settings.OpenRouterModel;
		string apiKey = RequireOpenRouterCredentials(model);
		using var png = new MemoryStream();
		crop.Save(png, System.Drawing.Imaging.ImageFormat.Png);
		// One transcription request per explicit retry, without also requesting translation.
		var result = await new OpenRouterOcrClient().RecognizeAsync(png.ToArray(), model, apiKey, cancellationToken);
		cancellationToken.ThrowIfCancellationRequested();
		string[] rows = result.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
		var blocks = new List<OcrTextBlock>();
		if (rows.Length == _lines.Count)
		{
			for (int i = 0; i < rows.Length; i++)
				blocks.Add(new OcrTextBlock($"C{i+1:000}", rows[i], _lines[i].CropBox, Array.Empty<OcrWordBox>()));
		}
		return new OcrOutcome(result.Text, "openrouter", result.ElapsedMs, blocks);
	}

	private string RequireOpenRouterCredentials(string model)
	{
		string? apiKey = CredentialStore.Load(CredentialStore.OpenRouterTarget);
		if (string.IsNullOrWhiteSpace(apiKey))
		{
			throw new OpenRouterOcrException(OpenRouterOcrErrorKind.NoKey, "未配置 OpenRouter Key（托盘 → OpenRouter 云端 OCR…）");
		}
		if (!_owner.Settings.OpenRouterConsent)
		{
			DialogResult result = MessageBox.Show(_owner, "将把当前选区截图上传到 OpenRouter（" + model + "）再试。\n只发送选区截图，不发送整屏或窗口标题。\n\n是否继续？", "OpenRouter 云端 OCR", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
			if (result != DialogResult.Yes)
			{
				throw new OperationCanceledException();
			}
			_owner.Settings.OpenRouterConsent = true;
			_owner.SettingsSaver(_owner.Settings);
		}
		return apiKey;
	}

	private void ApplyOutcome(OcrOutcome outcome, string source, long elapsedMs)
	{
		_lines.Clear();
		_lines.AddRange(BuildLines(outcome, _pixelRect, _selection));
		if (_lines.Count == 0)
		{
			SetError("未识别到文字");
			return;
		}
		_view.SetLines(_lines);
		_state = OcrViewState.Ready;
		_badgeCloud = source == "云端";
		_badgeError = false;
		_statusTitle = "识别文字";
		_statusBadge = source + " · " + elapsedMs + " ms";
		_toast = string.Empty;
		_scroll = 0;
		_owner.InvalidateAll();
	}

	private List<OcrHotspotLine> BuildLines(OcrOutcome outcome, Rectangle pixelRect, RectangleF selection)
	{
		List<OcrHotspotLine> lines = new List<OcrHotspotLine>();
		if (outcome.Blocks.Count > 0)
		{
			foreach (OcrTextBlock block in outcome.Blocks)
			{
				RectangleF cropBox = block.Bounds;
				RectangleF box = new RectangleF(pixelRect.X + cropBox.X, pixelRect.Y + cropBox.Y, cropBox.Width, cropBox.Height);
				box.Intersect(selection);
				if (box.Width < 2f || box.Height < 2f)
				{
					continue;
				}
				lines.Add(new OcrHotspotLine(block.Id, block.Text, box, cropBox));
			}
		}
		else if (!string.IsNullOrWhiteSpace(outcome.Text))
		{
			lines.Add(new OcrHotspotLine("T001", outcome.Text.Trim(), selection, new RectangleF(0f, 0f, pixelRect.Width, pixelRect.Height)));
		}
		return lines;
	}

	// ————————————————————————— 翻译 —————————————————————————

	private async Task TranslateAsync()
	{
		if (_state != OcrViewState.Ready || _lines.Count == 0 || _editor != null) return;
		if (_translatedTexts != null)
		{
			ToggleTranslated();
			return;
		}
		var settings = _owner.Settings;
		string provider = settings.EffectiveProvider;
		string service = provider switch
		{
			"local" => "离线", "mymemory" => "MyMemory", "openrouter" => "OpenRouter", _ => "DeepSeek"
		};
		var inputs = _lines.Select(line => new TranslationInput(line.Id, line.Text)).ToArray();
		var target = TranslationTargets.Resolve(settings.TargetLanguage, settings.SmartTranslation, inputs);
		if (inputs.Length > 100 || inputs.Sum(line => line.Text.Length) > 6000)
		{
			SetError("一次最多翻译 100 行、6000 字，请缩小选区");
			return;
		}
		string? apiKey = null;
		if (provider is "openrouter" or "deepseek")
		{
			try
			{
				apiKey = _owner.ReadTranslationKey(provider == "deepseek" ? CredentialStore.DeepSeekTarget : CredentialStore.OpenRouterTarget);
			}
			catch (Exception)
			{
				SetError("无法读取 " + service + " 密钥，请在托盘设置中重新保存");
				return;
			}
			if (string.IsNullOrWhiteSpace(apiKey))
			{
				SetError("请在托盘 → 设置中填写 " + service + " API Key");
				return;
			}
		}
		bool permitted = provider switch
		{
			"local" => true,
			"mymemory" => settings.MyMemoryConsent,
			"openrouter" => settings.FreeTranslationConsent,
			"deepseek" => settings.DeepSeekConsent,
			_ => false
		};
		if (!permitted)
		{
			string note = provider switch
			{
				"mymemory" => "将选区识别出的文字发给 MyMemory 及其翻译合作方。在线查询可能被记录，仅建议翻译公开内容。免密钥，每天有免费额度。",
				"openrouter" => "将选区识别出的文字发给 OpenRouter 和它选择的免费模型提供方。有额度限制，不会自动切到付费服务。",
				_ => "将选区识别出的文字发给 DeepSeek，按用量计费。"
			};
			DialogResult result = MessageBox.Show(_owner, note +
				"\n\n只发送文字，不上传图片。请避开敏感信息。\n允许今后使用此服务翻译吗？可在托盘设置里撤回。",
				"翻译为" + target.DisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
			if (result != DialogResult.Yes)
			{
				ShowToast("已取消翻译，仍可复制原文");
				return;
			}
			if (provider == "deepseek") settings.DeepSeekConsent = true;
			else if (provider == "openrouter") settings.FreeTranslationConsent = true;
			else settings.MyMemoryConsent = true;
			settings.TranslationProvider = provider;
			_owner.SettingsSaver(settings);
		}
		if (_disposed || _state != OcrViewState.Ready) return;
		_state = OcrViewState.Translating;
		_statusBadge = service + " · 正在译为" + target.DisplayName;
		_toast = string.Empty;
		_badgeError = false;
		StartTimer();
		_owner.InvalidateAll();
		CancellationToken token = _cts?.Token ?? CancellationToken.None;
		try
		{
			var dictionary = provider switch
			{
				"local" => await ChromeTranslation.TranslateBlocksAsync(inputs, target, token),
				"mymemory" => await Keyless.Value.TranslateBlocksAsync(inputs, target, token),
				"openrouter" => await Free.Value.TranslateBlocksAsync(inputs, apiKey!, null, token, target),
				"deepseek" => await (_owner.ProvidedDeepSeek ?? Paid.Value).TranslateBlocksAsync(inputs, apiKey!, null, token, target),
				_ => throw new InvalidOperationException("请在设置中选择翻译服务")
			};
			if (token.IsCancellationRequested || _state == OcrViewState.Off || _disposed)
			{
				return;
			}
			string[] translated = new string[_lines.Count];
			bool missing = false;
			for (int i = 0; i < _lines.Count; i++)
			{
				if (!dictionary.TryGetValue(_lines[i].Id, out string? value) || string.IsNullOrWhiteSpace(value))
				{
					missing = true;
					break;
				}
				translated[i] = value.Trim();
			}
			if (missing)
			{
				_state = OcrViewState.Ready;
				SetError("翻译失败：返回缺少部分文字块");
				return;
			}
			_translatedTexts = translated;
			for (int j = 0; j < _lines.Count; j++)
			{
				_lines[j].Translated = translated[j];
			}
			_sampleSource = _crop;
			_ownSampleSource = false;
			_state = OcrViewState.Ready;
			_statusBadge = service + " · " + target.DisplayName;
			_badgeError = false;
			_showTranslated = true;
			_layoutKey = string.Empty;
			ShowToast("已显示译文，点「原文」可切换");
		}
		catch (OperationCanceledException)
		{
			if (!token.IsCancellationRequested && _state != OcrViewState.Off)
			{
				_state = OcrViewState.Ready;
				_statusBadge = "翻译已取消";
				_badgeError = true;
				_owner.InvalidateAll();
			}
		}
		catch (InvalidOperationException error) when (provider == "local")
		{
			if (!token.IsCancellationRequested && !_disposed) SetError(error.Message);
		}
		catch (TextTooLongException ex2)
		{
			if (token.IsCancellationRequested || _disposed) return;
			_state = OcrViewState.Ready;
			SetError("翻译失败（文字超过 " + ex2.Limit + " 字，请缩小选区）");
		}
		catch (DeepSeekException ex3)
		{
			if (token.IsCancellationRequested || _disposed) return;
			_state = OcrViewState.Ready;
			SetError("翻译失败（" + ex3.Message + "）");
		}
		catch (Exception)
		{
			if (token.IsCancellationRequested || _disposed) return;
			_state = OcrViewState.Ready;
			SetError(service + " 翻译未完成，请按 F 重试");
		}
		finally
		{
			if (!token.IsCancellationRequested && !_disposed)
			{
				if (_state == OcrViewState.Translating) _state = OcrViewState.Ready;
				StopTimerIfIdle();
			}
		}
	}

	private void ToggleTranslated()
	{
		if (_translatedTexts == null)
		{
			return;
		}
		_showTranslated = !_showTranslated;
		_badgeError = false;
		_statusBadge = _showTranslated ? "译文 · 原地覆盖" : ("原文 · " + _lines.Count + " 行");
		_owner.InvalidateAll();
	}

	// ————————————————————————— 选择 / 复制 —————————————————————————

	private string CurrentRowText(int index)
	{
		OcrHotspotLine line = _lines[index];
		string? text = (_showTranslated && line.Translated != null) ? line.Translated : line.Text;
		return (text ?? line.Text).Trim();
	}

	private void SelectAll()
	{
		if (_editor != null)
		{
			_editor.SelectAll();
			_editor.Focus();
			return;
		}
		_view.SelectAll();
		_scroll = 0;
	}

	private void CancelPanelInteraction()
	{
		_dragging = _draggingInPanel = false;
		_dragOffset = null;
		_scrollGrab = null;
		_scrollThumb = RectangleF.Empty;
		_rowOffsets = Array.Empty<int>();
		_buttons.Clear();
		_panelRect = _listRect = _statusRect = RectangleF.Empty;
		_layoutKey = string.Empty;
		_maxScroll = 0;
		if (_editor != null)
		{
			_editor.Dispose();
			_editor = null;
		}
	}

	private string SelectionText()
	{
		if (_editor != null)
			return _editor.SelectionLength > 0 ? _editor.SelectedText : _editor.Text;

		return _view.HasSelection ? _view.GetSelectedText(_showTranslated) : _view.GetAllText(_showTranslated);
	}

	private void ToggleEditor()
	{
		if (_editor != null)
		{
			_editor.Dispose();
			_editor = null;
			_owner.Focus();
		}
		else
		{
			if (_state != OcrViewState.Ready || _lines.Count == 0 || _listRect.IsEmpty) return;
			_editor = new OcrCopyEditor(SelectionText(), _rowFont, CopyText);
			_owner.Controls.Add(_editor);
			PositionEditor();
			_editor.BringToFront();
			_editor.Focus();
			_editor.Select(0, 0);
		}
		_layoutKey = string.Empty;
		_hoverButton = -1;
		_owner.InvalidateAll();
	}

	private void PositionEditor()
	{
		if (_editor == null) return;
		var bounds = Rectangle.Round(_listRect);
		bounds.Inflate(-S(10f), -S(8f));
		_editor.Bounds = bounds;
	}

	private bool CopyText(bool merge = false)
	{
		string text = SelectionText();
		if (merge) text = OcrTextView.MergeLines(text);
		if (string.IsNullOrWhiteSpace(text))
		{
			ShowToast("没有可复制的文字");
			return false;
		}
		try
		{
			if (!ClipboardService.TrySetText(text))
			{
				ShowToast("剪贴板被其他程序占用，请稍后再试");
				return false;
			}
		}
		catch (Exception ex)
		{
			ShowToast("复制失败：" + ex.Message);
			return false;
		}
		ShowToast((merge ? "已合并复制 " : "已复制 ") + text.Length + " 字");
		return true;
	}

	// ————————————————————————— 绘制 —————————————————————————

	public void Paint(Graphics graphics)
	{
		if (!IsActive)
		{
			return;
		}
		EnsureFonts();
		DrawSelectionFrame(graphics);
		if (_showTranslated && _translatedTexts != null)
		{
			PaintTranslatedLayer(graphics);
			if (_view.GetSelectedLineCount() < _lines.Count)
				_view.PaintHighlight(graphics);
		}
		else
		{
			_view.PaintHighlight(graphics);
		}
		EnsureLayout(graphics);
		PaintPanel(graphics);
		PaintToast(graphics);
	}

	private void DrawSelectionFrame(Graphics graphics)
	{
		using Pen pen = new Pen(OcrTextView.SelectionBorder, 1.5f);
		graphics.DrawRectangle(pen, _selection.X, _selection.Y, _selection.Width, _selection.Height);
	}

	private void EnsureLayout(Graphics graphics)
	{
		string key = string.Join("|", _state, _showTranslated, _translatedTexts != null, _owner.ClientSize, _lines.Count, _owner.DeviceDpi, _editor != null);
		if (key == _layoutKey && !_panelRect.IsEmpty)
			return;

		_layoutKey = key;
		float margin = S(10f), gap = S(PanelGapSpec);
		float maxWidth = Math.Max(1, _owner.ClientSize.Width - margin * 2);
		float maxHeight = Math.Max(1, _owner.ClientSize.Height - margin * 2);
		float minWidth = Math.Min(maxWidth, S(PanelMinWidthSpec));
		float minHeight = Math.Min(maxHeight, S(224f));
		_panelWidth = Math.Min(maxWidth, S(PanelWidthSpec));
		_panelHeight = Math.Clamp(_selection.Height, minHeight, maxHeight);
		float left = _selection.Left - gap - margin;
		float right = _owner.ClientSize.Width - margin - gap - _selection.Right;
		float below = _owner.ClientSize.Height - margin - gap - _selection.Bottom;
		float above = _selection.Top - margin - gap;
		float x, y = _selection.Top;
		bool beside = Math.Max(left, right) >= minWidth;
		if (beside)
		{
			bool onRight = right >= _panelWidth || right >= left;
			_panelWidth = Math.Min(_panelWidth, onRight ? right : left);
			x = onRight ? _selection.Right + gap : _selection.Left - gap - _panelWidth;
		}
		else if (Math.Max(above, below) >= minHeight)
		{
			_panelHeight = Math.Min(_panelHeight, Math.Max(above, below));
			x = _selection.Left;
			y = below >= above ? _selection.Bottom + gap : _selection.Top - gap - _panelHeight;
		}
		else
		{
			// 全屏选区时先靠边，拖动标题可查看被遮挡的内容。
			x = right >= left ? _owner.ClientSize.Width - margin - _panelWidth : margin;
			_panelHeight = Math.Min(_panelHeight, S(540f));
		}
		int rowWidth = Math.Max(1, (int)_panelWidth - S(RowPadXSpec) * 2);
		_rowOffsets = new int[_lines.Count + 1];
		_rowOffsets[0] = S(6f);
		using var format = RowFormat();
		for (int i = 0; i < _lines.Count; i++)
		{
			SizeF size = graphics.MeasureString(CurrentRowText(i), _rowFont, rowWidth, format);
			_rowOffsets[i + 1] = _rowOffsets[i] + Math.Max(S(RowHeightSpec), (int)Math.Ceiling(size.Height) + S(8f));
		}
		if (beside)
		{
			float desired = _rowOffsets[^1] + S(6f) + S(PanelStatusHSpec) + S(PanelFooterHSpec) + S(ProgressHeightSpec);
			_panelHeight = Math.Max(_panelHeight, Math.Min(desired, Math.Min(maxHeight, S(540f))));
		}
		PositionPanel(_manualPosition ?? new PointF(x, y));
	}

	private static StringFormat RowFormat() => new StringFormat
	{
		Alignment = StringAlignment.Near,
		LineAlignment = StringAlignment.Center,
		Trimming = StringTrimming.None
	};

	private void PositionPanel(PointF desired)
	{
		float m = S(10f);
		float x = Math.Clamp(desired.X, m, Math.Max(m, _owner.ClientSize.Width - _panelWidth - m));
		float y = Math.Clamp(desired.Y, m, Math.Max(m, _owner.ClientSize.Height - _panelHeight - m));
		_panelRect = new RectangleF(x, y, _panelWidth, _panelHeight);
		_statusRect = new RectangleF(x, y, _panelWidth, S(PanelStatusHSpec));
		_footerRect = new RectangleF(x, y + _panelHeight - S(PanelFooterHSpec), _panelWidth, S(PanelFooterHSpec));
		float listTop = _statusRect.Bottom + S(ProgressHeightSpec);
		_listRect = new RectangleF(x, listTop, _panelWidth, Math.Max(1, _footerRect.Top - listTop));
		_maxScroll = Math.Max(0, _rowOffsets[^1] + S(6f) - (int)_listRect.Height);
		_scroll = Math.Clamp(_scroll, 0, _maxScroll);
		PositionEditor();
		_buttons.Clear();
		_buttons.Add(new BarButton
		{
			Kind = BarButtonKind.Close,
			Rect = new RectangleF(_statusRect.Right - S(36f), _statusRect.Top + S(6f), S(28f), S(28f))
		});
		float buttonHeight = S(ButtonHeightSpec);
		float buttonY = _footerRect.Top + (_footerRect.Height - buttonHeight) / 2f;
		float cursor = _footerRect.Left + S(12f);
		float unit = Math.Max(0f, (_footerRect.Width - S(24f)) / 328f);
		bool ready = _state == OcrViewState.Ready;
		if (_lines.Count == 0)
		{
			if (ready && IsCloudOcrEnabled() && _crop != null)
				Add(BarButtonKind.Cloud, "云端重试（上传选区）", 198);
			else
				Add(BarButtonKind.Close, "返回截图", 106);
			return;
		}
		if (_editor != null)
			Add(BarButtonKind.Edit, "返回结果", 104);
		else
		{
			Add(BarButtonKind.Edit, "选字编辑", 86, ready);
			if (_translatedTexts != null)
				Add(BarButtonKind.Toggle, _showTranslated ? "原文" : "译文", 60);
			else
				Add(BarButtonKind.Translate, "翻译", 60, ready);
		}
		cursor = _footerRect.Right - S(12f) - unit * 158;
		Add(BarButtonKind.MergeCopy, "合并复制", 90);
		Add(BarButtonKind.Copy, "复制", 60);

		void Add(BarButtonKind kind, string text, float width, bool enabled = true)
		{
			_buttons.Add(new BarButton
			{
				Kind = kind, Text = text, Primary = kind == BarButtonKind.Copy, Enabled = enabled,
				Rect = new RectangleF(cursor, buttonY, width * unit, buttonHeight)
			});
			cursor += (width + 8) * unit;
		}
	}

	private void PaintPanel(Graphics graphics)
	{
		if (_panelRect.Width <= 0f) return;
		for (int i = 1; i <= 4; i++)
		{
			var rect = RectangleF.Inflate(_panelRect, S(i), S(i));
			rect.Offset(0, S(2f));
			using var shadowPath = OcrTextView.RoundRect(rect, S(10f + i));
			using var shadow = new SolidBrush(Color.FromArgb(15 - 2 * i, 0, 0, 0));
			graphics.FillPath(shadow, shadowPath);
		}
		using var path = OcrTextView.RoundRect(_panelRect, S(10f));
		using var brush = new SolidBrush(PanelWhite);
		using var pen = new Pen(PanelBorder, 1f);
		graphics.FillPath(brush, path);
		graphics.DrawPath(pen, path);
		PaintStatusBar(graphics);
		if (_editor == null) PaintRowList(graphics);
		PaintFooter(graphics);
	}

	private void PaintStatusBar(Graphics graphics)
	{
		graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
		using var format = new StringFormat(StringFormatFlags.NoWrap)
		{
			Alignment = StringAlignment.Near,
			LineAlignment = StringAlignment.Center,
			Trimming = StringTrimming.EllipsisCharacter
		};
		float x = _statusRect.X + S(PanelPaddingSpec);
		using var titleBrush = new SolidBrush(Ink);
		string title = _editor != null ? "编辑副本" : _owner.QuickTranslate ? "截图翻译" : _owner.QuickOcr ? "快速识字" : _statusTitle;
		graphics.DrawString(title, _titleFont, titleBrush, new RectangleF(x, _statusRect.Y, S(76f), _statusRect.Height), format);
		string badge = _editor != null ? "可选字或修改后复制" : _statusBadge;
		if (_owner.QuickOcr && _editor == null && !_badgeError && _state == OcrViewState.Ready && _lines.Count != 0 && (!_owner.QuickTranslate || _translatedTexts != null))
			badge = "回车复制并退出 · " + badge;
		if (!string.IsNullOrEmpty(badge))
		{
			float right = _buttons[0].Rect.Left - S(6f);
			float width = Math.Min(Math.Max(1, right - x - S(84f)), graphics.MeasureString(badge, _badgeFont).Width + S(2f));
			var badgeRect = new RectangleF(right - width, _statusRect.Y, width, _statusRect.Height);
			bool error = _badgeError && _editor == null;
			using var dot = new SolidBrush(error ? ErrorRed : (_badgeCloud ? Color.FromArgb(84, 158, 255) : WeChatGreen));
			graphics.FillEllipse(dot, badgeRect.X - S(10f), badgeRect.Y + S(17f), S(6f), S(6f));
			using var textBrush = new SolidBrush(error ? ErrorRed : Muted);
			graphics.DrawString(badge, _badgeFont, textBrush, badgeRect, format);
		}
		using (Pen separator = new Pen(PanelSeparator, 1f))
			graphics.DrawLine(separator, _statusRect.Left, _statusRect.Bottom, _statusRect.Right, _statusRect.Bottom);
		if (_state == OcrViewState.Recognizing || _state == OcrViewState.Translating)
		{
			float progressY = _statusRect.Bottom;
			using (SolidBrush track = new SolidBrush(TrackGray))
			{
				graphics.FillRectangle(track, _statusRect.Left, progressY, _statusRect.Width, S(ProgressHeightSpec));
			}
			float segmentWidth = Math.Max(S(60f), _statusRect.Width * 0.28f);
			float travel = _statusRect.Width - segmentWidth;
			float phase = (_animationPhase % 24) / 24f;
			float triangle = (phase < 0.5f) ? (phase * 2f) : ((1f - phase) * 2f);
			float segmentX = _statusRect.Left + travel * triangle;
			using SolidBrush bar = new SolidBrush(WeChatGreen);
			graphics.FillRectangle(bar, segmentX, progressY, segmentWidth, S(ProgressHeightSpec));
		}
	}

	private float RowTop(int index) => _listRect.Top + _rowOffsets[index] - _scroll;

	private void PaintRowList(Graphics graphics)
	{
		var saved = graphics.Save();
		graphics.SetClip(_listRect, CombineMode.Intersect);
		if (_state == OcrViewState.Recognizing && _lines.Count == 0)
		{
			PaintSkeleton(graphics);
		}
		else if (_lines.Count == 0)
		{
			using var centered = new StringFormat
			{
				Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
				Trimming = StringTrimming.EllipsisCharacter
			};
			using var brush = new SolidBrush(Muted);
			string message = _badgeError ? _statusBadge : "暂无文字";
			graphics.DrawString(message, _rowFont, brush, RectangleF.Inflate(_listRect, -S(16f), -S(6f)), centered);
		}
		else
		{
			using var format = RowFormat();
			using var selectedBrush = new SolidBrush(SelectedRow);
			using var hoverBrush = new SolidBrush(HoverRow);
			using var stripe = new SolidBrush(WeChatGreen);
			using var ink = new SolidBrush(Ink);
			int firstVisible = NearestRow(_listRect.Location);
			for (int i = firstVisible; i < _lines.Count && RowTop(i) < _listRect.Bottom; i++)
			{
				float top = RowTop(i), height = _rowOffsets[i + 1] - _rowOffsets[i];
				bool selected = _view.HasSelection && i >= _view.SelectionStart && i <= _view.SelectionEnd;
				var rect = new RectangleF(_listRect.X + S(6f), top, _listRect.Width - S(12f), height);
				if (selected)
				{
					graphics.FillRectangle(selectedBrush, rect);
					graphics.FillRectangle(stripe, rect.Left, top, S(2f), height);
				}
				else if (i == _hoverLine)
					graphics.FillRectangle(hoverBrush, rect);
				var textRect = new RectangleF(_listRect.X + S(RowPadXSpec), top, Math.Max(1, _listRect.Width - S(RowPadXSpec) * 2), height);
				graphics.DrawString(CurrentRowText(i), _rowFont, ink, textRect, format);
			}
		}
		graphics.Restore(saved);
		PaintScrollBar(graphics);
	}

	private void PaintSkeleton(Graphics graphics)
	{
		float rowHeight = S(RowHeightSpec);
		int rows = Math.Min(5, Math.Max(3, (int)(_listRect.Height / rowHeight)));
		float[] widths = new float[5] { 0.62f, 0.84f, 0.45f, 0.72f, 0.56f };
		using SolidBrush brush = new SolidBrush(SkeletonGray);
		for (int i = 0; i < rows; i++)
		{
			float top = _listRect.Top + S(6f) + i * rowHeight + (rowHeight - S(14f)) / 2f;
			float width = (_listRect.Width - S(RowPadXSpec) * 2f) * widths[i % widths.Length];
			using GraphicsPath path = OcrTextView.RoundRect(new RectangleF(_listRect.Left + S(RowPadXSpec), top, width, S(14f)), S(3f));
			graphics.FillPath(brush, path);
		}
	}

	private void PaintScrollBar(Graphics graphics)
	{
		if (_maxScroll == 0 || _editor != null)
		{
			_scrollThumb = RectangleF.Empty;
			return;
		}
		float trackHeight = _listRect.Height;
		float thumbHeight = Math.Min(trackHeight, Math.Max(S(24f), trackHeight * trackHeight / (trackHeight + _maxScroll)));
		float top = _listRect.Top + (trackHeight - thumbHeight) * _scroll / _maxScroll;
		_scrollThumb = new RectangleF(_panelRect.Right - S(6f), top, S(4f), thumbHeight);
		using var thumb = new SolidBrush(_scrollGrab.HasValue ? Muted : Color.FromArgb(190, 195, 200));
		using var path = OcrTextView.RoundRect(_scrollThumb, S(2f));
		graphics.FillPath(thumb, path);
	}

	private void PaintFooter(Graphics graphics)
	{
		using (Pen separator = new Pen(PanelSeparator, 1f))
		{
			graphics.DrawLine(separator, _footerRect.Left, _footerRect.Top, _footerRect.Right, _footerRect.Top);
		}
		for (int i = 0; i < _buttons.Count; i++)
		{
			PaintButton(graphics, _buttons[i], i == _hoverButton);
		}
	}

	private void PaintButton(Graphics graphics, BarButton button, bool hovered)
	{
		RectangleF rect = button.Rect;
		if (rect.Width <= 0f || rect.Height <= 0f)
		{
			return;
		}
		Color fill;
		Color foreColor;
		Color border;
		if (button.Primary)
		{
			fill = ((hovered && button.Enabled) ? WeChatGreenDark : WeChatGreen);
			foreColor = Color.White;
			border = Color.Transparent;
		}
		else if (button.Kind == BarButtonKind.Close)
		{
			fill = (hovered ? HoverRow : Color.Transparent);
			foreColor = Muted;
			border = Color.Transparent;
		}
		else
		{
			fill = ((hovered && button.Enabled) ? HoverRow : Color.White);
			foreColor = (button.Enabled ? Color.FromArgb(77, 77, 77) : Color.FromArgb(196, 196, 196));
			border = ButtonBorder;
		}
		using (GraphicsPath path = OcrTextView.RoundRect(rect, S(6f)))
		{
			if (fill != Color.Transparent)
			{
				using SolidBrush brush = new SolidBrush(fill);
				graphics.FillPath(brush, path);
			}
			if (border != Color.Transparent)
			{
				using Pen pen = new Pen(border, 1f);
				graphics.DrawPath(pen, path);
			}
		}
		if (button.Kind == BarButtonKind.Close && button.Text.Length == 0)
		{
			var center = new PointF(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
			float half = S(4.5f);
			using var cross = new Pen(hovered ? Ink : Muted, S(1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
			graphics.DrawLine(cross, center.X - half, center.Y - half, center.X + half, center.Y + half);
			graphics.DrawLine(cross, center.X + half, center.Y - half, center.X - half, center.Y + half);
			return;
		}
		using StringFormat format = new StringFormat(StringFormatFlags.NoWrap)
		{
			Alignment = StringAlignment.Center,
			LineAlignment = StringAlignment.Center
		};
		using SolidBrush textBrush = new SolidBrush(foreColor);
		graphics.DrawString(button.Text, _buttonFont, textBrush, rect, format);
	}

	private void PaintToast(Graphics graphics)
	{
		if (string.IsNullOrEmpty(_toast))
		{
			return;
		}
		float maxWidth = Math.Min(S(ToastMaxWidthSpec), _owner.ClientSize.Width - S(16f));
		float textWidth = Math.Min(maxWidth - S(24f), graphics.MeasureString(_toast, _toastFont).Width);
		float width = textWidth + S(28f);
		float height = S(ToastHeightSpec);
		float x = (_owner.ClientSize.Width - width) / 2f;
		float y = _owner.ClientSize.Height - height - S(52f);
		RectangleF toastRect = new RectangleF(x, y, width, height);
		if (toastRect.IntersectsWith(_panelRect))
		{
			if (_panelRect.Left > width + S(16f))
				toastRect.X = _panelRect.Left - width - S(12f);
			else if (_owner.ClientSize.Width - _panelRect.Right > width + S(16f))
				toastRect.X = _panelRect.Right + S(12f);
			else
				toastRect.Y = Math.Max(S(8f), _panelRect.Top - height - S(8f));
		}
		using GraphicsPath path = OcrTextView.RoundRect(toastRect, S(6f));
		using SolidBrush brush = new SolidBrush(ToastBg);
		graphics.FillPath(brush, path);
		using StringFormat format = new StringFormat
		{
			Alignment = StringAlignment.Center,
			LineAlignment = StringAlignment.Center,
			Trimming = StringTrimming.EllipsisCharacter
		};
		graphics.DrawString(_toast, _toastFont, Brushes.White, toastRect, format);
	}

	// ————————————————————————— 鼠标 / 键盘 —————————————————————————

	public bool HandleKey(Keys keyData)
	{
		switch (keyData)
		{
		case Keys.Escape:
			if (_editor != null) ToggleEditor();
			else ExitOcr();
			return true;
		case Keys.C | Keys.Control:
			CopyText();
			return true;
		case Keys.C | Keys.Control | Keys.Shift:
			CopyText(true);
			return true;
		case Keys.E | Keys.Control:
		case Keys.F2:
			ToggleEditor();
			return true;
		case Keys.A | Keys.Control:
			SelectAll();
			_owner.InvalidateAll();
			return true;
		}
		if (_editor != null) return false;
		switch (keyData)
		{
		case Keys.F:
			_ = TranslateAsync();
			return true;
		case Keys.T:
		case Keys.F4:
			ExitOcr();
			return true;
		case Keys.Return:
			if (_owner.QuickTranslate && _state != OcrViewState.Ready) return true;
			if (CopyText())
			{
				if (_owner.QuickOcr) _owner.FinishQuickOcr();
				else ExitOcr();
			}
			return true;
		case Keys.PageDown:
		case Keys.PageUp:
			ScrollBy((int)_listRect.Height * (keyData == Keys.PageDown ? 1 : -1));
			return true;
		default:
			return false;
		}
	}

	public void HandleMouseWheel(MouseEventArgs e)
	{
		if (_editor == null) ScrollBy((int)Math.Round(-e.Delta * S(90f) / 120f));
	}

	private void ScrollBy(int delta)
	{
		if (_maxScroll <= 0) return;
		_scroll = Math.Clamp(_scroll + delta, 0, _maxScroll);
		_owner.InvalidateRegion(Rectangle.Ceiling(_panelRect));
	}

	public bool HandleMouseDown(MouseEventArgs e)
	{
		if (e.Button == MouseButtons.Right)
		{
			_contextMenu.Show(_owner, e.Location);
			return true;
		}
		if (e.Button != MouseButtons.Left) return true;
		int button = ButtonIndexAt(e.Location);
		if (button >= 0)
		{
			ActivateButton(_buttons[button]);
			return true;
		}
		if (_statusRect.Contains(e.Location))
		{
			_dragOffset = new PointF(e.X - _panelRect.X, e.Y - _panelRect.Y);
			_owner.SetMouseCapture(true);
			return true;
		}
		if (_editor != null)
		{
			_editor.Focus();
			return true;
		}
		if (!_scrollThumb.IsEmpty && _listRect.Contains(e.Location) && e.X >= _listRect.Right - S(8f))
		{
			if (e.Y >= _scrollThumb.Top && e.Y < _scrollThumb.Bottom)
			{
				_scrollGrab = e.Y - _scrollThumb.Top;
				_owner.SetMouseCapture(true);
			}
			else
				ScrollBy((int)_listRect.Height * (e.Y > _scrollThumb.Bottom ? 1 : -1));
			return true;
		}
		bool inPanel = _panelRect.Contains(e.Location);
		int line = inPanel ? RowAt(e.Location) : _view.HitTest(e.Location);
		if (line < 0 || line >= _lines.Count) return true;
		_dragAnchor = (Control.ModifierKeys & Keys.Shift) != 0 && _view.HasSelection ? _view.SelectionStart : line;
		_view.SelectRange(_dragAnchor, line);
		if (!inPanel) EnsureRowVisible(line);
		if (e.Clicks > 1 && _state == OcrViewState.Ready)
			ToggleEditor();
		else
		{
			_draggingInPanel = inPanel;
			_dragging = true;
			_owner.SetMouseCapture(true);
		}
		_owner.InvalidateAll();
		return true;
	}

	public void HandleMouseMove(MouseEventArgs e)
	{
		if (_dragOffset.HasValue)
		{
			_manualPosition = new PointF(e.X - _dragOffset.Value.X, e.Y - _dragOffset.Value.Y);
			PositionPanel(_manualPosition.Value);
			_owner.InvalidateAll();
			return;
		}
		if (_scrollGrab.HasValue)
		{
			float position = (e.Y - _listRect.Top - _scrollGrab.Value) / Math.Max(1, _listRect.Height - _scrollThumb.Height);
			_scroll = (int)Math.Round(Math.Clamp(position, 0f, 1f) * _maxScroll);
			_owner.InvalidateRegion(Rectangle.Ceiling(_panelRect));
			return;
		}
		if (_dragging)
		{
			int line = _draggingInPanel ? NearestRow(e.Location) : _view.HitTest(e.Location);
			if (line < 0 && !_draggingInPanel) line = _view.NearestLine(e.Location);
			if (line >= 0 && (Math.Min(_dragAnchor, line) != _view.SelectionStart || Math.Max(_dragAnchor, line) != _view.SelectionEnd))
			{
				_view.SelectRange(_dragAnchor, line);
				if (!_draggingInPanel || !_listRect.Contains(e.Location)) EnsureRowVisible(line);
				_owner.InvalidateAll();
			}
			return;
		}
		int button = ButtonIndexAt(e.Location);
		int hover = _editor != null ? -1 : _panelRect.Contains(e.Location) ? RowAt(e.Location) : _view.HitTest(e.Location);
		if (hover != _hoverLine || button != _hoverButton)
		{
			_hoverLine = hover;
			_hoverButton = button;
			_view.SetHover(hover);
			_owner.InvalidateAll();
		}
		_owner.Cursor = button >= 0 || _scrollThumb.Contains(e.Location) ? Cursors.Hand :
			_statusRect.Contains(e.Location) ? Cursors.SizeAll : hover >= 0 ? Cursors.IBeam : Cursors.Default;
	}

	public void HandleMouseUp(MouseEventArgs e)
	{
		if (_dragging || _dragOffset.HasValue || _scrollGrab.HasValue)
		{
			_dragging = _draggingInPanel = false;
			_dragOffset = null;
			_scrollGrab = null;
			_owner.SetMouseCapture(false);
			_owner.InvalidateAll();
		}
	}

	public void HandleMouseLeave()
	{
		_hoverLine = _hoverButton = -1;
		_view.SetHover(-1);
		_owner.Cursor = Cursors.Default;
		_owner.InvalidateAll();
	}

	private int ButtonIndexAt(Point point)
	{
		for (int i = 0; i < _buttons.Count; i++)
		{
			if (_buttons[i].Rect.Contains(point))
			{
				return i;
			}
		}
		return -1;
	}

	private int RowAt(PointF point)
	{
		if (!_listRect.Contains(point) || _rowOffsets.Length <= 1) return -1;
		float offset = point.Y - _listRect.Top + _scroll;
		return offset < _rowOffsets[0] || offset >= _rowOffsets[^1] ? -1 : NearestRow(point);
	}

	private int NearestRow(PointF point)
	{
		if (_rowOffsets.Length <= 1) return -1;
		int raw = Array.BinarySearch(_rowOffsets, (int)Math.Floor(point.Y - _listRect.Top + _scroll));
		return Math.Clamp(raw < 0 ? ~raw - 1 : raw, 0, _rowOffsets.Length - 2);
	}

	private void EnsureRowVisible(int row)
	{
		if (row < 0 || row + 1 >= _rowOffsets.Length) return;
		int top = _rowOffsets[row], bottom = _rowOffsets[row + 1];
		if (top < _scroll || bottom - top > _listRect.Height) _scroll = top;
		else if (bottom > _scroll + _listRect.Height) _scroll = (int)Math.Ceiling(bottom - _listRect.Height);
		_scroll = Math.Clamp(_scroll, 0, _maxScroll);
	}

	private void ActivateButton(BarButton button)
	{
		if (!button.Enabled)
		{
			return;
		}
		switch (button.Kind)
		{
		case BarButtonKind.Copy:
			CopyText();
			break;
		case BarButtonKind.MergeCopy:
			CopyText(true);
			break;
		case BarButtonKind.Edit:
			ToggleEditor();
			break;
		case BarButtonKind.Cloud:
			RetryCloud();
			break;
		case BarButtonKind.Translate:
			_ = TranslateAsync();
			break;
		case BarButtonKind.Toggle:
			ToggleTranslated();
			break;
		case BarButtonKind.Close:
			ExitOcr();
			break;
		}
	}

	// ————————————————————————— 原位译文（直接绘制，避免预渲染位图问题） —————————————————————————

	private void PaintTranslatedLayer(Graphics graphics)
	{
		if (_translatedTexts == null)
		{
			return;
		}
		graphics.SmoothingMode = SmoothingMode.AntiAlias;
		graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
		for (int i = 0; i < _lines.Count && i < _translatedTexts.Length; i++)
		{
			OcrHotspotLine line = _lines[i];
			string text = _translatedTexts[i];
			if (string.IsNullOrWhiteSpace(text))
			{
				continue;
			}
			RectangleF box = line.Box;
			if (box.Width < 4f || box.Height < 4f)
			{
				continue;
			}
			bool darkTheme = Luminance(SampleCropBackground(line.CropBox)) < 0.45;
			Color plateColor = darkTheme ? Color.FromArgb(24, 24, 24) : Color.FromArgb(252, 252, 252);
			Color foreground = darkTheme ? Color.White : Color.FromArgb(20, 20, 20);
			using (SolidBrush plate = new SolidBrush(plateColor))
			{
				graphics.FillRectangle(plate, box.X - 2f, box.Y - 2f, box.Width + 4f, box.Height + 4f);
			}
			DrawFittedString(graphics, text, box, foreground);
		}
	}

	private Color SampleCropBackground(RectangleF cropBox)
	{
		Bitmap? source = _sampleSource;
		if (source == null)
		{
			return Color.White;
		}
		int left = (int)MathF.Floor(cropBox.Left);
		int top = (int)MathF.Floor(cropBox.Top);
		int right = (int)MathF.Ceiling(cropBox.Right);
		int bottom = (int)MathF.Ceiling(cropBox.Bottom);
		int[] xs = new int[4] { left - 3, right + 3, left - 3, right + 3 };
		int[] ys = new int[4] { top - 3, top - 3, bottom + 3, bottom + 3 };
		long r = 0L;
		long g = 0L;
		long b = 0L;
		int count = 0;
		for (int i = 0; i < 4; i++)
		{
			int x = Math.Clamp(xs[i], 0, source.Width - 1);
			int y = Math.Clamp(ys[i], 0, source.Height - 1);
			Color c = source.GetPixel(x, y);
			r += c.R;
			g += c.G;
			b += c.B;
			count++;
		}
		if (count == 0)
		{
			return Color.White;
		}
		return Color.FromArgb((int)(r / count), (int)(g / count), (int)(b / count));
	}

	private static double Luminance(Color color)
	{
		return (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255.0;
	}

	private void DrawFittedString(Graphics graphics, string text, RectangleF box, Color color)
	{
		float pixels = Math.Max(7f, Math.Min(S(18f), box.Height * 0.72f));
		RectangleF layout = new RectangleF(box.X + S(2f), box.Y + S(1f), Math.Max(4f, box.Width - S(4f)), Math.Max(4f, box.Height - S(2f)));
		using StringFormat format = new StringFormat(StringFormatFlags.NoWrap)
		{
			Alignment = StringAlignment.Near,
			LineAlignment = StringAlignment.Center,
			Trimming = StringTrimming.EllipsisCharacter
		};
		using var sample = CreateUiFont(pixels, FontStyle.Regular);
		float fullWidth = graphics.MeasureString(text, sample).Width;
		float fit = pixels * Math.Min(1f, layout.Width / Math.Max(1f, fullWidth));
		using Font font = CreateUiFont(Math.Clamp(fit, Math.Min(pixels, S(9f)), pixels), FontStyle.Regular);
		using SolidBrush brush = new SolidBrush(color);
		graphics.DrawString(text, font, brush, layout, format);
	}
	// ————————————————————————— 预览（--ocr-preview 真实绘制路径） —————————————————————————

	public void LoadPreview(RectangleF selection, OcrOutcome outcome, Rectangle pixelRect, Bitmap? sampleSource, string[]? translatedLines, bool showTranslated, string badge, int[]? selectedRows = null, int hoverLine = -1, string? toast = null)
	{
		ResetSessionState();
		_selection = selection;
		_pixelRect = pixelRect;
		_state = OcrViewState.Ready;
		_lines.Clear();
		_lines.AddRange(BuildLines(outcome, pixelRect, selection));
		_view.SetLines(_lines);
		_statusTitle = "识别文字";
		_statusBadge = badge;
		_badgeError = false;
		_badgeCloud = badge.Contains("云端", StringComparison.Ordinal);
		_sampleSource = sampleSource;
		_ownSampleSource = (sampleSource != null);
		if (translatedLines != null && translatedLines.Length == _lines.Count)
		{
			_translatedTexts = translatedLines.ToArray();
			for (int i = 0; i < _lines.Count; i++)
			{
				_lines[i].Translated = translatedLines[i];
			}
			_showTranslated = showTranslated;
		}
		if (selectedRows != null && selectedRows.Length >= 2)
		{
			_view.SelectRange(selectedRows[0], selectedRows[1]);
		}
		if (hoverLine >= 0)
		{
			_hoverLine = hoverLine;
			_view.SetHover(hoverLine);
		}
		if (!string.IsNullOrEmpty(toast))
		{
			_toast = toast;
			_toastUntilTicks = long.MaxValue;
		}
		_owner.SetOcrViewActive(true);
	}

	public void LoadPreviewLoading(RectangleF selection)
	{
		ResetSessionState();
		_selection = selection;
		_state = OcrViewState.Recognizing;
		_statusTitle = "识别文字";
		_statusBadge = "识别中…";
		_badgeError = false;
		_badgeCloud = false;
		StartTimer();
		_owner.SetOcrViewActive(true);
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		CancelPanelInteraction();
		_state = OcrViewState.Off;
		try
		{
			_animationTimer.Stop();
			_animationTimer.Dispose();
		}
		catch
		{
		}
		try
		{
			_cts?.Cancel();
			_cts?.Dispose();
		}
		catch
		{
		}
		_cts = null;
		_crop?.Dispose();
		_crop = null;
		if (_ownSampleSource) _sampleSource?.Dispose();
		_sampleSource = null;
		_contextMenu.Dispose();
		_titleFont.Dispose();
		_badgeFont.Dispose();
		_rowFont.Dispose();
		_buttonFont.Dispose();
		_toastFont.Dispose();
	}
}
