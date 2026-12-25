using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CommandAShot.Core;

namespace CommandAShot.Windows;

public sealed class OpenRouterSettingsForm : Form
{
	private sealed record ModelChoice(string Id, string Display)
	{
		public override string ToString()
		{
			return Display;
		}
	}

	private readonly AppSettings _working;

	private readonly Action<AppSettings> _onSaved;

	private readonly CheckBox _enabled;

	private readonly ComboBox _model;

	private readonly TextBox _apiKey;

	private readonly Label _keyStatus;

	private readonly Button _testKey;

	private readonly OpenRouterOcrClient _client = new OpenRouterOcrClient();

	private readonly Button _save;

	private readonly Button _cancel;

	private static readonly ModelChoice[] Models = new ModelChoice[3]
	{
		new ModelChoice("google/gemini-2.5-flash", "Gemini 2.5 Flash（推荐：较准，速度均衡）"),
		new ModelChoice("qwen/qwen3-vl-30b-a3b-instruct", "Qwen3-VL 30B（更便宜）"),
		new ModelChoice("google/gemini-2.5-flash-lite", "Gemini 2.5 Flash Lite（更快/更便宜）")
	};

	public OpenRouterSettingsForm(AppSettings settings, Action<AppSettings> onSaved)
	{
		_working = settings.Clone();
		_onSaved = onSaved;
		Text = "轻截 · OpenRouter 云端 OCR";
		base.FormBorderStyle = FormBorderStyle.FixedDialog;
		base.StartPosition = FormStartPosition.CenterScreen;
		base.MaximizeBox = false;
		base.MinimizeBox = false;
		base.ShowInTaskbar = false;
		base.TopMost = true;
		base.AutoScaleMode = AutoScaleMode.Font;
		Font = new Font("Microsoft YaHei UI", 9.5f);
		base.ClientSize = new Size(600, 440);
		TableLayoutPanel tableLayoutPanel = new TableLayoutPanel
		{
			Dock = DockStyle.Fill,
			ColumnCount = 2,
			Padding = new Padding(18),
			AutoSize = false
		};
		tableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120f));
		tableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		for (int i = 0; i < 7; i++)
		{
			tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		}
		_enabled = new CheckBox
		{
			Text = "允许手动上传选区到 OpenRouter 重新识别",
			AutoSize = true,
			Checked = string.Equals(_working.OcrProvider, "openrouter", StringComparison.OrdinalIgnoreCase),
			Margin = new Padding(0, 6, 0, 10)
		};
		_model = new ComboBox
		{
			DropDownStyle = ComboBoxStyle.DropDownList,
			Width = 360
		};
		ModelChoice[] models = Models;
		foreach (ModelChoice item in models)
		{
			_model.Items.Add(item);
		}
		int num = Models.ToList().FindIndex((ModelChoice model) => string.Equals(model.Id, _working.OpenRouterModel, StringComparison.OrdinalIgnoreCase));
		_model.SelectedIndex = ((num >= 0) ? num : 0);
		_apiKey = new TextBox
		{
			Width = 250,
			UseSystemPasswordChar = true
		};
		Button button = new Button
		{
			Text = "保存 Key",
			AutoSize = true
		};
		button.Click += delegate
		{
			SaveKey();
		};
		_testKey = new Button
		{
			Text = "测试 Key",
			AutoSize = true
		};
		_testKey.Click += async delegate
		{
			await TestKeyAsync();
		};
		Button button2 = new Button
		{
			Text = "删除",
			AutoSize = true
		};
		button2.Click += delegate
		{
			DeleteKey();
		};
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			AutoSize = true,
			WrapContents = false,
			Margin = new Padding(0)
		};
		flowLayoutPanel.Controls.Add(_apiKey);
		flowLayoutPanel.Controls.Add(button);
		flowLayoutPanel.Controls.Add(_testKey);
		flowLayoutPanel.Controls.Add(button2);
		_keyStatus = new Label
		{
			AutoSize = true,
			ForeColor = Color.DimGray,
			Margin = new Padding(0, 4, 0, 6)
		};
		Label control = new Label
		{
			AutoSize = true,
			MaximumSize = new Size(520, 0),
			ForeColor = Color.DimGray,
			Text = "只有手动重试会上传当前选区图片（含标注），由 OpenRouter 转发给所选模型提供方，可能产生费用。密钥保存在 Windows 凭据管理器。"
		};
		FlowLayoutPanel flowLayoutPanel2 = new FlowLayoutPanel
		{
			FlowDirection = FlowDirection.RightToLeft,
			Dock = DockStyle.Fill,
			AutoSize = true,
			Margin = new Padding(0, 12, 0, 0)
		};
		_cancel = new Button
		{
			Text = "取消",
			AutoSize = true,
			DialogResult = DialogResult.Cancel
		};
		_save = new Button
		{
			Text = "保存",
			AutoSize = true
		};
		_save.Click += delegate
		{
			SaveClicked();
		};
		flowLayoutPanel2.Controls.Add(_cancel);
		flowLayoutPanel2.Controls.Add(_save);
		Label control2 = new Label
		{
			Text = "按 T 先在本地识别。需要重试时，右键识别面板选择“用云端重新识别”。",
			AutoSize = true,
			ForeColor = Color.DimGray,
			MaximumSize = new Size(520, 0)
		};
		tableLayoutPanel.Controls.Add(control2, 0, 0);
		tableLayoutPanel.SetColumnSpan(control2, 2);
		tableLayoutPanel.Controls.Add(_enabled, 0, 1);
		tableLayoutPanel.SetColumnSpan(_enabled, 2);
		tableLayoutPanel.Controls.Add(new Label
		{
			Text = "模型",
			AutoSize = true,
			Anchor = AnchorStyles.Left
		}, 0, 2);
		tableLayoutPanel.Controls.Add(_model, 1, 2);
		tableLayoutPanel.Controls.Add(new Label
		{
			Text = "OpenRouter Key",
			AutoSize = true,
			Anchor = AnchorStyles.Left
		}, 0, 3);
		tableLayoutPanel.Controls.Add(flowLayoutPanel, 1, 3);
		tableLayoutPanel.Controls.Add(_keyStatus, 1, 4);
		tableLayoutPanel.Controls.Add(control, 0, 5);
		tableLayoutPanel.SetColumnSpan(control, 2);
		tableLayoutPanel.Controls.Add(flowLayoutPanel2, 0, 6);
		tableLayoutPanel.SetColumnSpan(flowLayoutPanel2, 2);
		base.Controls.Add(tableLayoutPanel);
		base.AcceptButton = _save;
		base.CancelButton = _cancel;
		base.Load += delegate
		{
			RefreshKeyStatus();
		};
	}

	private void SaveClicked()
	{
		if (_enabled.Checked && !CredentialStore.HasKey("CommandAShot/OpenRouter") && string.IsNullOrWhiteSpace(_apiKey.Text))
		{
			MessageBox.Show(this, "启用云端 OCR 需要先保存 OpenRouter Key。", "OpenRouter", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
		else
		{
			if (!string.IsNullOrWhiteSpace(_apiKey.Text) && !ConfirmKeyShape(_apiKey.Text.Trim()))
			{
				return;
			}
			if (!string.IsNullOrWhiteSpace(_apiKey.Text))
			{
				try
				{
					CredentialStore.Save(_apiKey.Text.Trim(), "CommandAShot/OpenRouter");
					_apiKey.Clear();
				}
				catch (Exception ex)
				{
					MessageBox.Show(this, ex.Message, "保存 Key", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
					return;
				}
			}
			_working.OcrProvider = (_enabled.Checked ? "openrouter" : "local");
			_working.OpenRouterModel = (_model.SelectedItem as ModelChoice)?.Id ?? "google/gemini-2.5-flash";
			_working.OpenRouterConsent = _enabled.Checked;
			_onSaved(_working.Clone());
			base.DialogResult = DialogResult.OK;
			Close();
		}
	}

	private async Task TestKeyAsync()
	{
		string text = _apiKey.Text.Trim();
		if (string.IsNullOrWhiteSpace(text))
		{
			text = CredentialStore.Load("CommandAShot/OpenRouter") ?? string.Empty;
		}
		if (string.IsNullOrWhiteSpace(text))
		{
			MessageBox.Show(this, "先粘贴或保存 OpenRouter Key。", "测试 Key", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
			return;
		}
		_testKey.Enabled = false;
		try
		{
			await _client.ValidateKeyAsync(text, CancellationToken.None);
			MessageBox.Show(this, "OpenRouter Key 有效。\n\n这次只请求了 GET /key，没有上传截图。", "测试 Key", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
		}
		catch (OpenRouterOcrException ex)
		{
			MessageBox.Show(this, ex.Message, "测试 Key", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
		catch (Exception ex2)
		{
			MessageBox.Show(this, "测试 Key 失败：" + ex2.Message, "测试 Key", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
		finally
		{
			_testKey.Enabled = true;
		}
	}

	private bool ConfirmKeyShape(string key)
	{
		if (key.StartsWith("sk-or-", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		return MessageBox.Show(this, "这个字符串看起来不是 OpenRouter Key（通常以 sk-or-v1- 开头），很可能是 DeepSeek Key。\n\n仍然保存吗？", "确认 OpenRouter Key", MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation) == DialogResult.Yes;
	}

	private void SaveKey()
	{
		if (string.IsNullOrWhiteSpace(_apiKey.Text))
		{
			MessageBox.Show(this, "先粘贴 OpenRouter Key。", "OpenRouter", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
		}
		else if (ConfirmKeyShape(_apiKey.Text.Trim()))
		{
			try
			{
				CredentialStore.Save(_apiKey.Text.Trim(), "CommandAShot/OpenRouter");
				_apiKey.Clear();
				RefreshKeyStatus();
				MessageBox.Show(this, "已保存到 Windows 凭据管理器（不会显示明文）。\n可点“测试 Key”确认。", "OpenRouter", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, ex.Message, "保存 Key", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			}
		}
	}

	private void DeleteKey()
	{
		try
		{
			CredentialStore.Delete("CommandAShot/OpenRouter");
			RefreshKeyStatus();
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, ex.Message, "删除 Key", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
	}

	private void RefreshKeyStatus()
	{
		_keyStatus.Text = (CredentialStore.HasKey("CommandAShot/OpenRouter") ? "状态：已保存（明文不显示）" : "状态：未保存");
	}
}

