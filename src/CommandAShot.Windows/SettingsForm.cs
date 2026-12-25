using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CommandAShot.Core;

namespace CommandAShot.Windows;

public sealed class SettingsForm : Form
{
	private sealed record OcrChoice(string? Tag, string DisplayName)
	{
		public override string ToString() => DisplayName;
	}

	private static readonly Color Muted = Color.FromArgb(97, 106, 115);
	private static readonly Color Accent = Color.FromArgb(4, 128, 70);
	private static readonly string[] Providers = { "local", "mymemory", "openrouter", "deepseek" };
	private readonly AppSettings _working;
	private readonly Action<AppSettings> _onSaved;
	private readonly HotkeyBox _hotkey = new() { BackColor = Color.White };
	private readonly ComboBox _ocrLanguage = Choice();
	private readonly ComboBox _provider = Choice();
	private readonly ComboBox _targetLanguage = Choice();
	private readonly TextBox _apiKey = new() { UseSystemPasswordChar = true, Dock = DockStyle.Fill, Margin = new Padding(0, 3, 8, 3) };
	private readonly Button _remove = new() { Text = "删除密钥", AutoSize = true, Margin = Padding.Empty, Enabled = false };
	private readonly Label _keyStatus = Hint("");
	private readonly CheckBox _consent = new() { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
	private readonly TableLayoutPanel _offline = new()
	{
		ColumnCount = 2, RowCount = 2, Height = 80, Padding = new Padding(12, 6, 12, 6),
		Margin = new Padding(0, 12, 0, 2), Dock = DockStyle.Fill
	};
	private readonly Label _checkResult = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty };
	private readonly Label _checkHint = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty, ForeColor = Muted };
	private readonly Button _recheck = new()
	{
		Text = "重新检测", AccessibleName = "重新检测离线翻译兼容性", AutoSize = true, Anchor = AnchorStyles.Right,
		FlatStyle = FlatStyle.Flat, BackColor = Color.White, Margin = new Padding(8, 0, 0, 0)
	};
	private CancellationTokenSource? _checking;
	private bool _deletePending;
	private bool _hasKey;

	private string Service => _working.TranslationProvider == "deepseek" ? "DeepSeek" : "OpenRouter";
	private string? KeyTarget => _working.TranslationProvider switch
	{
		"openrouter" => CredentialStore.OpenRouterTarget,
		"deepseek" => CredentialStore.DeepSeekTarget,
		_ => null
	};

	public SettingsForm(AppSettings settings, IReadOnlyList<OcrLanguage> languages, Action<AppSettings> onSaved)
	{
		_working = settings.Clone();
		_onSaved = onSaved;
		SuspendLayout();
		Text = "轻截设置";
		StartPosition = FormStartPosition.CenterScreen;
		FormBorderStyle = FormBorderStyle.FixedDialog;
		MaximizeBox = MinimizeBox = false;
		AutoScaleDimensions = new SizeF(96, 96);
		AutoScaleMode = AutoScaleMode.Dpi;
		Font = new Font("Microsoft YaHei UI", 9.5f);
		BackColor = Color.White;
		ForeColor = Color.FromArgb(30, 36, 42);
		ClientSize = new Size(580, 510);

		_hotkey.SetValue(HotkeyText.TryParse(_working.Hotkey, out var keys) ? keys : Keys.A | Keys.Shift | Keys.Control);
#if LITE
		_ocrLanguage.Items.Add(new OcrChoice(null, "自动 · Windows 识别"));
		const string localHint = "精简版使用 Windows 离线识别，需要对应的语言包。";
#else
		_ocrLanguage.Items.Add(new OcrChoice(null, "自动 · 本地增强（推荐）"));
		const string localHint = "自动模式优先用本地模型，指定语言时使用 Windows 识别。";
#endif
		_ocrLanguage.SelectedIndex = 0;
		foreach (OcrLanguage language in languages)
		{
			int index = _ocrLanguage.Items.Add(new OcrChoice(language.Tag, "Windows · " + language.DisplayName));
			if (string.Equals(language.Tag, _working.OcrLanguageTag, StringComparison.OrdinalIgnoreCase))
				_ocrLanguage.SelectedIndex = index;
		}

		_provider.Items.AddRange(new object[]
		{
			"本机 Chrome · 免费离线（仅中英）",
			"MyMemory · 免费在线（免密钥，有每日限额）",
			"OpenRouter · 免费模型（有额度限制）",
			"DeepSeek · 按量付费"
		});
		_provider.SelectedIndex = Math.Max(0, Array.IndexOf(Providers, _working.EffectiveProvider));

		var keyRow = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
		keyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
		keyRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
		keyRow.Controls.Add(_apiKey, 0, 0);
		keyRow.Controls.Add(_remove, 1, 0);

		var grid = new TableLayoutPanel
		{
			Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
			Padding = new Padding(24, 18, 24, 18), ColumnCount = 2, RowCount = 0, Margin = Padding.Empty
		};
		grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
		grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
		void Row(string? caption, Control control)
		{
			int row = grid.RowCount++;
			grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			if (caption != null)
			{
				grid.Controls.Add(new Label
				{
					Text = caption, AutoSize = true, Anchor = AnchorStyles.Left,
					Margin = new Padding(0, 10, 26, 0)
				}, 0, row);
				control.Margin = new Padding(0, 10, 0, 0);
				control.Dock = DockStyle.Fill;
				grid.Controls.Add(control, 1, row);
			}
			else
			{
				grid.Controls.Add(control, 0, row);
				grid.SetColumnSpan(control, 2);
			}
			control.TabIndex = row;
		}
		Row(null, Section("截图与识字"));
		Row("截图快捷键", _hotkey);
		Row("识别语言", _ocrLanguage);
		Row(null, Hint(localHint));
		Row(null, new Panel { Height = 1, Dock = DockStyle.Fill, BackColor = Color.FromArgb(231, 235, 239), Margin = new Padding(0, 16, 0, 14) });
		Row(null, Section("翻译"));
		Row(null, Hint("框选后点“翻译”或按 F，自动识别并翻译选区文字。"));
		Row("翻译服务", _provider);
		Row("翻译目标", _targetLanguage);
		_offline.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
		_offline.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
		_offline.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
		_offline.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
		_offline.Controls.Add(_checkResult, 0, 0);
		_offline.Controls.Add(_checkHint, 0, 1);
		_offline.Controls.Add(_recheck, 1, 0);
		_offline.SetRowSpan(_recheck, 2);
		_recheck.FlatAppearance.BorderColor = Color.FromArgb(211, 219, 217);
		_recheck.Click += (_, _) => _ = CheckOfflineAsync();
		Row(null, _offline);
		Row("API 密钥", keyRow);
		var keyCaption = grid.GetControlFromPosition(0, grid.RowCount - 1)!;
		Row(null, _keyStatus);
		Row(null, _consent);
		Row(null, Hint("翻译不上传截图，也不会自动切换到付费服务。云端识图需另行授权。"));

		var save = new Button
		{
			Text = "保存", Size = new Size(88, 34), BackColor = Accent, ForeColor = Color.White,
			FlatStyle = FlatStyle.Flat, Margin = new Padding(10, 0, 0, 0), TabIndex = 1
		};
		save.FlatAppearance.BorderSize = 0;
		var cancel = new Button { Text = "取消", Size = save.Size, DialogResult = DialogResult.Cancel, Margin = Padding.Empty, TabIndex = 0 };
		var footer = new FlowLayoutPanel
		{
			Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false,
			Padding = new Padding(24, 12, 24, 12), BackColor = Color.FromArgb(245, 247, 249), TabIndex = 1
		};
		footer.Controls.Add(save);
		footer.Controls.Add(cancel);
		var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabIndex = 0 };
		scroll.Controls.Add(grid);
		Controls.Add(scroll);
		Controls.Add(footer);
		AcceptButton = save;
		CancelButton = cancel;
		save.Click += (_, _) => SaveClicked();
		_remove.Click += (_, _) =>
		{
			_deletePending = !_deletePending;
			UpdateKeyHint();
		};
		_apiKey.TextChanged += (_, _) => UpdateKeyHint();
		void RefreshService()
		{
			CancelCheck();
			grid.SuspendLayout();
			SelectService();
			bool local = _working.TranslationProvider == "local";
			_offline.Visible = local;
			_keyStatus.Visible = !local;
			keyRow.Visible = keyCaption.Visible = KeyTarget != null;
			grid.ResumeLayout(true);
			grid.PerformLayout();
			int maxHeight = Screen.FromControl(this).WorkingArea.Height - (Height - ClientSize.Height) - 24;
			ClientSize = new Size(ClientSize.Width, Math.Min(maxHeight, grid.Height + footer.Height));
			if (Bottom > Screen.FromControl(this).WorkingArea.Bottom) Top = Screen.FromControl(this).WorkingArea.Bottom - Height;
			if (local) _ = CheckOfflineAsync();
		}
		Load += (_, _) =>
		{
			RefreshService();
			_consent.CheckedChanged += (_, _) =>
			{
				switch (_working.TranslationProvider)
				{
				case "mymemory": _working.MyMemoryConsent = _consent.Checked; break;
				case "openrouter": _working.FreeTranslationConsent = _consent.Checked; break;
				case "deepseek": _working.DeepSeekConsent = _consent.Checked; break;
				}
			};
			_provider.SelectedIndexChanged += (_, _) => RefreshService();
			CenterToScreen();
		};
		ResumeLayout(true);
	}

	private static ComboBox Choice() => new() { DropDownStyle = ComboBoxStyle.DropDownList };
	private static Label Section(string text) => new() { Text = text, AutoSize = true, ForeColor = Accent, Margin = Padding.Empty };
	private static Label Hint(string text) => new()
	{
		Text = text, ForeColor = Muted, AutoSize = true, Margin = new Padding(0, 6, 0, 0)
	};

	private void CancelCheck()
	{
		var previous = _checking;
		_checking = null;
		previous?.Cancel();
	}

	private async Task CheckOfflineAsync()
	{
		if (_checking != null || _working.TranslationProvider != "local" || IsDisposed || Disposing) return;
		using var check = new CancellationTokenSource();
		_checking = check;
		var token = check.Token;
		_recheck.Enabled = false;
		_offline.BackColor = Color.FromArgb(245, 247, 249);
		_checkResult.ForeColor = ForeColor;
		_checkResult.Text = "正在检测中英离线翻译…";
		_checkHint.Text = "使用内置短句测试两个方向，无需联网。";
		(bool Ok, string Message) result;
		try
		{
			result = await ChromeTranslation.CheckCompatibilityAsync(token);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
		catch (Exception) { result = (false, "离线翻译检测未完成，请重新检测。"); }

		// A previous request can finish after switching away and back to this service.
		if (_checking != check || IsDisposed || Disposing) return;
		_checking = null;
		_offline.BackColor = result.Ok ? Color.FromArgb(237, 248, 242) : Color.FromArgb(255, 247, 235);
		_checkResult.ForeColor = result.Ok ? Accent : Color.FromArgb(147, 74, 6);
		_checkResult.Text = result.Message;
		_checkHint.Text = result.Ok ? "文字留在本机。翻译其他语种请手动选择在线服务。" :
			"需要在线翻译时，在“翻译服务”选 MyMemory 并保存。";
		_recheck.Enabled = true;
	}

	protected override void OnFormClosing(FormClosingEventArgs e)
	{
		base.OnFormClosing(e);
		if (!e.Cancel) CancelCheck();
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing) CancelCheck();
		base.Dispose(disposing);
	}

	private void SelectService()
	{
		// Never carry a typed secret or a pending deletion across providers.
		_apiKey.Clear();
		_apiKey.ClearUndo();
		_deletePending = false;
		_working.TranslationProvider = Providers[_provider.SelectedIndex];
		bool local = _working.TranslationProvider == "local";
		_hasKey = KeyTarget is string target && CredentialStore.HasKey(target);
		_consent.Visible = !local;
		(_consent.Text, _consent.Checked) = _working.TranslationProvider switch
		{
			"mymemory" => ("允许翻译时将识别文字发送给 MyMemory 及翻译合作方", _working.MyMemoryConsent),
			"openrouter" => ("允许翻译时将识别文字发送给 OpenRouter 及其模型提供方", _working.FreeTranslationConsent),
			"deepseek" => ("允许翻译时将识别文字发送给 DeepSeek", _working.DeepSeekConsent),
			_ => ("", false)
		};
		var fixedTarget = _targetLanguage.Items.Count == 0
			? (_working.SmartTranslation && _working.TargetLanguage == "zh" ? null : TranslationTargets.Find(_working.TargetLanguage))
			: _targetLanguage.SelectedItem as TranslationTarget;
		_targetLanguage.BeginUpdate();
		_targetLanguage.Items.Clear();
		_targetLanguage.Items.Add(local ? "智能互译 · 中文译英语，英语译中文" : "智能互译 · 中文译英语，其余译中文");
		foreach (var language in TranslationTargets.All)
			if (!local || language.Id is "zh" or "en") _targetLanguage.Items.Add(language);
		_targetLanguage.SelectedIndex = fixedTarget == null ? 0 : Math.Max(0, _targetLanguage.Items.IndexOf(fixedTarget));
		_targetLanguage.EndUpdate();
		UpdateKeyHint();
	}

	private void UpdateKeyHint()
	{
		_keyStatus.ForeColor = Muted;
		if (_working.TranslationProvider == "local") return;
		if (_working.TranslationProvider == "mymemory")
		{
			_keyStatus.Text = "无需密钥或邮箱。请避免翻译含有个人信息、密码等敏感内容的截图。";
			return;
		}
		bool typed = !string.IsNullOrWhiteSpace(_apiKey.Text);
		_apiKey.Enabled = !_deletePending;
		_apiKey.PlaceholderText = _hasKey ? "已保存，留空保留原密钥" : $"粘贴 {Service} API 密钥";
		_remove.Enabled = _hasKey && !typed;
		_remove.Text = _deletePending ? "撤销删除" : "删除密钥";
		_keyStatus.ForeColor = _deletePending ? Color.Firebrick : Muted;
		string state = _deletePending ? "待删除" : typed ? "待保存，切换服务会清空输入" : _hasKey ? "已保存" : "尚未保存";
		string note = _working.TranslationProvider == "deepseek" ? "仅用于翻译" : "与手动云端识别共用";
		_keyStatus.Text = $"{Service} 密钥{state}，{note}。";
	}

	private void SaveClicked()
	{
		if (!HotkeyText.TryParse(_hotkey.Text, out var keys) || HotkeyText.IsReserved(keys))
		{
			MessageBox.Show(this, "请使用 Ctrl、Alt 或 Shift 搭配字母、数字或功能键。", "截图快捷键无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			return;
		}
		_working.Hotkey = HotkeyText.Format(keys);
		_working.OcrLanguageTag = (_ocrLanguage.SelectedItem as OcrChoice)?.Tag;
		_working.SmartTranslation = _targetLanguage.SelectedIndex == 0;
		_working.TargetLanguage = (_targetLanguage.SelectedItem as TranslationTarget)?.Id ?? "zh";
		try
		{
			string? target = KeyTarget;
			if (target != null && _deletePending)
			{
				string message = target == CredentialStore.DeepSeekTarget
					? "删除本机保存的 DeepSeek 密钥？重新填写前无法使用 DeepSeek 翻译。"
					: "删除本机保存的 OpenRouter 共用密钥？OpenRouter 翻译和手动云端识别都将无法使用，直到重新填写密钥。";
				if (MessageBox.Show(this, message, "确认删除密钥", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
					return;
				CredentialStore.Delete(target);
			}
			else if (target != null && !string.IsNullOrWhiteSpace(_apiKey.Text))
			{
				CredentialStore.Save(_apiKey.Text.Trim(), target);
			}
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, ex.Message, "无法更新 " + Service + " 密钥", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			return;
		}
		_apiKey.Clear();
		_onSaved(_working.Clone());
		DialogResult = DialogResult.OK;
		Close();
	}
}
