using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;


namespace CommandAShot.Windows;

internal static class Diagnostics
{
	public static int Run(string[] args)
	{
		string text = ResolvePath(args);
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(text))!);
			string contents = BuildReport();
			File.WriteAllText(text, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			MessageBox.Show("诊断已写入：\n" + text + "\n\n该文件不含截图、剪贴板内容或 API Key，可直接发给开发者。", "轻截 诊断", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
			return 0;
		}
		catch (Exception ex)
		{
			MessageBox.Show("诊断失败：" + ex.Message + "\n\n目标路径：\n" + text, "轻截 诊断", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			return 1;
		}
	}

	private static string ResolvePath(string[] args)
	{
		int num = Array.FindIndex(args, (string arg) => arg.Equals("--diagnose", StringComparison.OrdinalIgnoreCase));
		if (num >= 0 && num + 1 < args.Length && !args[num + 1].StartsWith("--", StringComparison.Ordinal))
		{
			return Path.GetFullPath(args[num + 1]);
		}
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CommandAShot", "diagnostics.txt");
	}

	private static string BuildReport()
	{
		StringBuilder stringBuilder = new StringBuilder(2048);
		stringBuilder.AppendLine("轻截 · Windows 诊断");
		stringBuilder.AppendLine("time: " + DateTimeOffset.Now.ToString("O"));
		stringBuilder.AppendLine("utc: " + DateTimeOffset.UtcNow.ToString("O"));
		stringBuilder.AppendLine("version: " + (typeof(Diagnostics).Assembly.GetName().Version?.ToString() ?? "unknown"));
		stringBuilder.AppendLine("os: " + RuntimeInformation.OSDescription);
		stringBuilder.AppendLine("osArch: " + RuntimeInformation.OSArchitecture);
		stringBuilder.AppendLine("processArch: " + RuntimeInformation.ProcessArchitecture);
		stringBuilder.AppendLine("os64: " + Environment.Is64BitOperatingSystem);
		stringBuilder.AppendLine("process64: " + Environment.Is64BitProcess);
		stringBuilder.AppendLine("framework: " + RuntimeInformation.FrameworkDescription);
		stringBuilder.AppendLine("admin: " + IsAdministrator());
		SettingsStore settingsStore = new SettingsStore();
		AppSettings appSettings = settingsStore.Load();
		stringBuilder.AppendLine("settingsPath: " + settingsStore.FilePath);
		stringBuilder.AppendLine("hotkey: " + appSettings.Hotkey);
		Keys keys;
		bool flag = HotkeyText.TryParse(appSettings.Hotkey, out keys);
		stringBuilder.AppendLine("hotkeyParses: " + flag);
		if (flag)
		{
			stringBuilder.AppendLine("hotkeyNormalized: " + HotkeyText.Format(keys));
		}
		stringBuilder.AppendLine("ocrLanguage: " + (appSettings.OcrLanguageTag ?? "(auto)"));
		stringBuilder.AppendLine("ocrProvider: " + appSettings.OcrProvider);
		stringBuilder.AppendLine("openRouterModel: " + appSettings.OpenRouterModel);
		stringBuilder.AppendLine("openRouterConsent: " + appSettings.OpenRouterConsent);
		stringBuilder.AppendLine("openRouterKey: " + (CredentialStore.HasKey("CommandAShot/OpenRouter") ? "saved" : "none"));
		stringBuilder.AppendLine("translationProvider: " + appSettings.EffectiveProvider);
		stringBuilder.AppendLine("translationTarget: " + appSettings.TargetLanguage);
		stringBuilder.AppendLine("offlineTranslation: " + ChromeTranslation.CheckCompatibilityAsync(default).GetAwaiter().GetResult().Message);
		stringBuilder.AppendLine("deepSeekConsent: " + appSettings.DeepSeekConsent);
		stringBuilder.AppendLine("screens:");
		Screen[] allScreens = Screen.AllScreens;
		foreach (Screen screen in allScreens)
		{
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder3 = stringBuilder2;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(33, 5, stringBuilder2);
			handler.AppendLiteral("  ");
			handler.AppendFormatted(screen.DeviceName);
			handler.AppendLiteral(" primary=");
			handler.AppendFormatted(screen.Primary);
			handler.AppendLiteral(" ");
			handler.AppendLiteral("bounds=");
			handler.AppendFormatted(screen.Bounds);
			handler.AppendLiteral(" working=");
			handler.AppendFormatted(screen.WorkingArea);
			handler.AppendLiteral(" dpi=");
			handler.AppendFormatted(GetDpi(screen));
			stringBuilder3.AppendLine(ref handler);
		}
		stringBuilder.AppendLine("systemDpi: " + GetSystemDpi());
		stringBuilder.AppendLine("ocr:");
		try
		{
			stringBuilder.AppendLine("  maxImageDimension: " + OcrService.MaxImageDimension);
			IReadOnlyList<OcrLanguage> languages = OcrService.GetLanguages();
			stringBuilder.AppendLine("  languages: " + languages.Count);
			foreach (OcrLanguage item in languages)
			{
				StringBuilder stringBuilder2 = stringBuilder;
				StringBuilder stringBuilder4 = stringBuilder2;
				StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(7, 2, stringBuilder2);
				handler.AppendLiteral("    ");
				handler.AppendFormatted(item.Tag);
				handler.AppendLiteral(" | ");
				handler.AppendFormatted(item.DisplayName);
				stringBuilder4.AppendLine(ref handler);
			}
		}
		catch (Exception ex)
		{
			stringBuilder.AppendLine("  error: " + ex.GetType().Name + ": " + ex.Message);
		}
		try
		{
			stringBuilder.AppendLine("deepSeekKeyStored: " + CredentialStore.HasKey());
		}
		catch (Exception ex2)
		{
			stringBuilder.AppendLine("deepSeekKeyStored: error " + ex2.GetType().Name);
		}
		using (Process process = Process.GetCurrentProcess())
		{
			stringBuilder.AppendLine("workingSetMB: " + process.WorkingSet64 / 1024 / 1024);
			stringBuilder.AppendLine("privateMemoryMB: " + process.PrivateMemorySize64 / 1024 / 1024);
		}
		stringBuilder.AppendLine("gcHeapMB: " + GC.GetTotalMemory(forceFullCollection: false) / 1024 / 1024);
		stringBuilder.AppendLine("privacy: no screenshot, no clipboard read, no network request, no key value");
		return stringBuilder.ToString();
	}

	internal static bool IsAdministrator()
	{
		try
		{
			using WindowsIdentity ntIdentity = WindowsIdentity.GetCurrent();
			return new WindowsPrincipal(ntIdentity).IsInRole(WindowsBuiltInRole.Administrator);
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static string GetDpi(Screen screen)
	{
		try
		{
			NativeMethods.NativePoint point = default(NativeMethods.NativePoint);
			point.X = screen.Bounds.Left + screen.Bounds.Width / 2;
			point.Y = screen.Bounds.Top + screen.Bounds.Height / 2;
			nint num = NativeMethods.MonitorFromPoint(point, 2u);
			if (num == IntPtr.Zero)
			{
				return "unknown";
			}
			uint dpiX;
			uint dpiY;
			return (NativeMethods.GetDpiForMonitor(num, 0, out dpiX, out dpiY) == 0) ? $"{dpiX}x{dpiY}" : "unknown";
		}
		catch (Exception)
		{
			return "unknown";
		}
	}

	private static string GetSystemDpi()
	{
		try
		{
			using Graphics graphics = Graphics.FromHwnd(IntPtr.Zero);
			return $"{graphics.DpiX}x{graphics.DpiY}";
		}
		catch (Exception)
		{
			return "unknown";
		}
	}
}


