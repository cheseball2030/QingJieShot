using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CommandAShot.Windows;

public sealed class AppContext : ApplicationContext
{
	private readonly SettingsStore _store = new SettingsStore();

	private readonly NotifyIcon _tray;

	private readonly HotkeyWindow _hotkey;

	private readonly ToolStripMenuItem _captureItem;

	private readonly ToolStripMenuItem _pauseItem;

	private readonly ToolStripMenuItem _settingsItem;

	private readonly ToolStripMenuItem _cloudOcrItem;

	private readonly ToolStripMenuItem _clearItem;

	private readonly ToolStripMenuItem _startupItem;

	private readonly ToolStripMenuItem _exitItem;

	private readonly Icon _trayIcon;

	private nint _trayIconHandle;

	private AppSettings _settings;

	private OverlayForm? _overlay;

	private SettingsForm? _settingsForm;

	private nint _previousForeground;

	private bool _busy;

	private bool _paused;

	private bool _disposed;

	public AppContext()
	{
		_settings = _store.Load();
		_hotkey = new HotkeyWindow();
		_trayIcon = AppIcon.Create(out _trayIconHandle);
		var contextMenuStrip = new TrayMenu();
		_captureItem = new ToolStripMenuItem("截图");
		_captureItem.Click += delegate
		{
			BeginCapture(CaptureAction.Image, fromMenu: true);
		};
		var translateItem = new ToolStripMenuItem("截图翻译", null, (_, _) => BeginCapture(CaptureAction.Translate, fromMenu: true));
		var readItem = new ToolStripMenuItem("提取文字", null, (_, _) => BeginCapture(CaptureAction.Read, fromMenu: true));
		_pauseItem = new ToolStripMenuItem("暂停快捷键");
		_pauseItem.Click += delegate
		{
			TogglePause();
		};
		_startupItem = new ToolStripMenuItem("开机自启");
		_startupItem.ToolTipText = "登录时自动启动（仅当前用户，HKCU Run；可随时关闭）";
		_startupItem.Click += delegate
		{
			ToggleStartup();
		};
		_settingsItem = new ToolStripMenuItem("设置…");
		_settingsItem.Click += delegate
		{
			OpenSettings();
		};
		_cloudOcrItem = new ToolStripMenuItem("OpenRouter 云端 OCR…");
		_cloudOcrItem.Click += delegate
		{
			OpenCloudOcrSettings();
		};
		_clearItem = new ToolStripMenuItem("清空剪贴板");
		_clearItem.Click += delegate
		{
			ClearClipboard();
		};
		_exitItem = new ToolStripMenuItem("退出");
		_exitItem.Click += delegate
		{
			ExitApp();
		};
		var pinItem = new ToolStripMenuItem("关闭所有贴图", null, (_, _) => ClosePins());
		var stopScroll = new ToolStripMenuItem("取消滚动长截图", null, (_, _) => ScrollCapture.Cancel());
		var help = new ToolStripMenuItem("快捷键说明", null, (_, _) => ShowHelp());
		contextMenuStrip.Items.AddRange(new ToolStripItem[]
		{
			_captureItem,
			translateItem,
			readItem,
			new ToolStripSeparator(),
			stopScroll,
			pinItem,
			_pauseItem,
			_startupItem,
			new ToolStripSeparator(),
			_settingsItem,
			_cloudOcrItem,
			_clearItem,
			help,
			new ToolStripSeparator(),
			_exitItem
		});
		contextMenuStrip.Opening += delegate
		{
			pinItem.Visible = Application.OpenForms.OfType<PinnedImageForm>().Any();
			stopScroll.Visible = ScrollCapture.Active;
			_pauseItem.Checked = _paused;
			var shortcut = _paused || !_hotkey.Registered ? "" : HotkeyText.Format(ParseHotkey(_settings.Hotkey));
			_captureItem.ShortcutKeyDisplayString = shortcut;
			translateItem.ShortcutKeyDisplayString = shortcut.Length > 0 ? shortcut + "  F" : "";
			readItem.ShortcutKeyDisplayString = shortcut.Length > 0 ? shortcut + "  T" : "";
			translateItem.Enabled = readItem.Enabled = _captureItem.Enabled = !_busy && !ScrollCapture.Active;
			_startupItem.Checked = StartupManager.IsEnabledSafe();
			_cloudOcrItem.Checked = string.Equals(_settings.OcrProvider, "openrouter", StringComparison.OrdinalIgnoreCase);
		};
		_tray = new NotifyIcon
		{
			Icon = _trayIcon,
			Text = "Command A Shot",
			Visible = true,
			ContextMenuStrip = contextMenuStrip
		};
		_tray.DoubleClick += delegate
		{
			BeginCapture();
		};
		_hotkey.Pressed += BeginCapture;
		bool num = ApplyHotkey(report: true);
		UpdateMenu();
		if (num && !File.Exists(_store.FilePath))
		{
			ShowBalloon("Command A Shot", "按 " + HotkeyText.Format(ParseHotkey(_settings.Hotkey)) + " 开始截图；右键托盘可设置，或开启开机自启。");
		}
	}

	private static void ClosePins()
	{
		foreach (var pin in Application.OpenForms.OfType<PinnedImageForm>().ToArray()) pin.Close();
	}

	private void ShowHelp()
	{
		MessageBox.Show(
			$"{HotkeyText.Format(ParseHotkey(_settings.Hotkey))}    在鼠标所在屏幕截图\n\n" +
			"单击选窗口，拖动框选，Ctrl+A 选全屏\n框选前按 C 取色，R 恢复上次选区，T 或 F4 快速识字\n方向键移动选区或贴图，按住 Shift 每次移动 10 像素\n\n" +
			"双击选区或按 Enter 复制图片，Ctrl+S 保存\nF3、Ctrl+T 或中键贴图，Shift+双击贴图切换缩略图\nL 或 Ctrl+L 滚动长截图，W 添加文字\nP 画笔，R 矩形，O 椭圆，A 箭头，M 马赛克，B 遮盖\nCtrl+Z 撤销，Ctrl+Y 重做，V 回到移动模式\n\n" +
			"框选前后按 F 翻译，T 提取文字，Ctrl+E 编辑或选字\nCtrl+C 复制，Ctrl+Shift+C 合并换行复制\n快速识字或翻译时 Enter 复制并退出，Esc 返回上一步",
			"Command A Shot  " + Application.ProductVersion, MessageBoxButtons.OK, MessageBoxIcon.Information);
	}

	private static Keys ParseHotkey(string text)
	{
		if (!HotkeyText.TryParse(text, out var keys))
		{
			return Keys.A | Keys.Shift | Keys.Control;
		}
		return keys;
	}

	private bool ApplyHotkey(bool report)
	{
		if (_paused)
		{
			_hotkey.Unregister();
			UpdateMenu();
			return true;
		}
		if (!HotkeyText.TryParse(_settings.Hotkey, out var keys))
		{
			_settings.Hotkey = "Ctrl+Shift+A";
			keys = Keys.A | Keys.Shift | Keys.Control;
		}
		if (_hotkey.Register(keys))
		{
			UpdateMenu();
			return true;
		}
		_hotkey.Unregister();
		UpdateMenu();
		if (report)
		{
			ShowBalloon("快捷键不可用", HotkeyText.Format(keys) + " 已被其他程序占用。右键托盘 → 设置里换一个组合。", ToolTipIcon.Warning);
		}
		return false;
	}

	private void UpdateMenu()
	{
		_captureItem.Enabled = !_busy;
		_pauseItem.Checked = _paused;
		_startupItem.Checked = StartupManager.IsEnabledSafe();
		_cloudOcrItem.Checked = string.Equals(_settings.OcrProvider, "openrouter", StringComparison.OrdinalIgnoreCase);
		string text = HotkeyText.Format(ParseHotkey(_settings.Hotkey));
		_captureItem.ShortcutKeyDisplayString = (_paused ? string.Empty : text);
		_tray.Text = "Command A Shot · " + (_paused ? "已暂停" : _hotkey.Registered ? text : "快捷键被占用");
		_hotkey.Text = _tray.Text;
		if (_tray.Text.Length > 63)
		{
			_tray.Text = _tray.Text.Substring(0, 63);
		}
	}

	private void BeginCapture() => BeginCapture(CaptureAction.Image, fromMenu: false);

	private async void BeginCapture(CaptureAction action, bool fromMenu)
	{
		if (_busy || ScrollCapture.Active)
		{
			return;
		}
		_busy = true;
		UpdateMenu();
		_previousForeground = NativeMethods.GetForegroundWindow();
		List<Form> hidden = new List<Form>();
		var settingsForm = _settingsForm;
		if (settingsForm != null && !settingsForm.IsDisposed && settingsForm.Visible)
		{
			hidden.Add(settingsForm);
			settingsForm.Hide();
		}
		try
		{
			// Allow the tray popup or settings window to disappear before reading pixels.
			if (fromMenu || hidden.Count != 0 || _tray.ContextMenuStrip?.Visible == true)
				await Task.Delay(145);
			else
				await Task.Yield();
			if (_disposed) return;
			Screen screen = Screen.FromPoint(Cursor.Position);
			Bitmap screenImage = CaptureService.Capture(screen);
			OverlayForm overlay = new OverlayForm(screenImage, screen, _settings, SaveSettingsFromOverlay, delegate
			{
			});
			overlay.ActionAfterSelection = action;
			overlay.ReadWindowBounds();
			_overlay = overlay;
			overlay.FormClosed += delegate
			{
				if (_overlay == overlay)
				{
					_overlay = null;
				}
				_busy = false;
				if (!_disposed)
				{
					UpdateMenu();
					RestoreHidden(hidden);
					if (!Application.OpenForms.OfType<PinnedImageForm>().Any(p => p.ContainsFocus))
						ForegroundHelper.Restore(_previousForeground);
				}
			};
			overlay.Show();
			ForegroundHelper.Force(overlay);
		}
		catch (Exception ex)
		{
			_busy = false;
			UpdateMenu();
			RestoreHidden(hidden);
			ForegroundHelper.Restore(_previousForeground);
			MessageBox.Show("截图失败：" + ex.Message + ErrorLog.MessageSuffix(ex, "BeginCapture"), "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
	}

	private static void RestoreHidden(IEnumerable<Form> hidden)
	{
		foreach (Form item in hidden)
		{
			if (!item.IsDisposed)
			{
				item.Show();
			}
		}
	}

	private void SaveSettingsFromOverlay(AppSettings settings)
	{
		_settings = settings;
		try
		{
			_store.Save(_settings);
		}
		catch (Exception)
		{
		}
		UpdateMenu();
	}

	private void OpenSettings()
	{
		var settingsForm = _settingsForm;
		if (settingsForm != null && !settingsForm.IsDisposed)
		{
			settingsForm.Show();
			settingsForm.Activate();
			return;
		}
		try
		{
			SettingsForm form = new SettingsForm(_settings.Clone(), OcrService.GetLanguages(), delegate(AppSettings saved)
			{
				AppSettings settings = _settings;
				_settings = saved;
				if (!ApplyHotkey(report: false))
				{
					_settings = settings;
					ApplyHotkey(report: false);
					MessageBox.Show("这个快捷键已被系统或其他程序占用，已保留原来的组合。", "快捷键不可用", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
				}
				else
				{
					try
					{
						_store.Save(_settings);
					}
					catch (Exception ex2)
					{
						MessageBox.Show("设置已应用，但保存到磁盘失败：" + ex2.Message, "设置", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
					}
					UpdateMenu();
				}
			});
			_settingsForm = form;
			form.FormClosed += delegate
			{
				if (_settingsForm == form)
				{
					_settingsForm = null;
				}
			};
			form.Show();
			ForegroundHelper.Force(form);
		}
		catch (Exception ex)
		{
			MessageBox.Show("打开设置失败：" + ex.Message + ErrorLog.MessageSuffix(ex, "OpenSettings"), "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
	}

	private void OpenCloudOcrSettings()
	{
		try
		{
			using OpenRouterSettingsForm openRouterSettingsForm = new OpenRouterSettingsForm(_settings.Clone(), delegate(AppSettings saved)
			{
				_settings = saved;
				try
				{
					_store.Save(_settings);
				}
				catch (Exception ex2)
				{
					MessageBox.Show("云端 OCR 设置已应用，但保存失败：" + ex2.Message, "OpenRouter", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
				}
				UpdateMenu();
			});
			openRouterSettingsForm.ShowDialog();
		}
		catch (Exception ex)
		{
			MessageBox.Show("打开 OpenRouter 设置失败：" + ex.Message + ErrorLog.MessageSuffix(ex, "OpenRouterSettings"), "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
	}

	private void TogglePause()
	{
		if (!_busy)
		{
			_paused = !_paused;
			if (_paused)
			{
				_hotkey.Unregister();
			}
			else if (!ApplyHotkey(report: true))
			{
				_paused = true;
				_hotkey.Unregister();
				ShowBalloon("快捷键不可用", "原来的组合已被占用，快捷键保持暂停。", ToolTipIcon.Warning);
			}
			UpdateMenu();
		}
	}

	private void ClearClipboard()
	{
		ClipboardService.Clear();
		ShowBalloon("剪贴板", "已清空系统剪贴板。");
	}

	private void ToggleStartup()
	{
		try
		{
			bool flag = !StartupManager.IsEnabled();
			StartupManager.SetEnabled(flag);
			_startupItem.Checked = flag;
			ShowBalloon("开机自启", flag ? "已加入当前用户启动项（HKCU Run），下次登录自动启动。" : "已移除开机自启。");
		}
		catch (Exception ex)
		{
			_startupItem.Checked = StartupManager.IsEnabledSafe();
			MessageBox.Show("设置开机自启失败：" + ex.Message, "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
	}

	private void ExitApp()
	{
		if (_disposed) return;
		CloseResources();
		ExitThread();
	}

	private void CloseResources()
	{
		if (_disposed) return;
		_disposed = true;
		ScrollCapture.Cancel();
		ClosePins();
		_overlay?.Close();
		_settingsForm?.Close();
		_hotkey.Dispose();
		_tray.Visible = false;
		_tray.ContextMenuStrip?.Dispose();
		_tray.Dispose();
		_trayIcon.Dispose();
		if (_trayIconHandle != IntPtr.Zero)
		{
			NativeMethods.DestroyIcon(_trayIconHandle);
			_trayIconHandle = IntPtr.Zero;
		}
	}

	private void ShowBalloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
	{
		try
		{
			_tray.ShowBalloonTip(3000, title, text, icon);
		}
		catch (Exception)
		{
		}
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing) CloseResources();
		base.Dispose(disposing);
	}
}
