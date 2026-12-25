using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CommandAShot.Windows;

internal static class StartupManager
{
	private const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

	private const string ValueName = "轻截";

	private static string Command
	{
		get
		{
			string? text = Environment.ProcessPath;
			if (string.IsNullOrWhiteSpace(text))
			{
				text = Application.ExecutablePath;
			}
			return "\"" + text + "\" --startup";
		}
	}

	public static bool IsEnabled()
	{
		using var registryKey = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
		return registryKey?.GetValue(ValueName) is string a && string.Equals(a, Command, StringComparison.OrdinalIgnoreCase);
	}

	public static bool IsEnabledSafe()
	{
		try
		{
			return IsEnabled();
		}
		catch (Exception)
		{
			return false;
		}
	}

	public static void SetEnabled(bool enabled)
	{
		using var registryKey = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey, writable: true) ?? throw new InvalidOperationException("无法打开当前用户启动项注册表。");
		if (enabled)
		{
			registryKey.SetValue(ValueName, Command, RegistryValueKind.String);
		}
		else
		{
			registryKey.DeleteValue(ValueName, throwOnMissingValue: false);
		}
	}
}

