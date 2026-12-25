using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CommandAShot.Windows;

internal static class StartupManager
{
	private const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

	private const string ValueName = "CommandAShot";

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
		using var registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", writable: false);
		return registryKey?.GetValue("CommandAShot") is string a && string.Equals(a, Command, StringComparison.OrdinalIgnoreCase);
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
		using var registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", writable: true) ?? Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", writable: true) ?? throw new InvalidOperationException("无法打开当前用户启动项注册表。");
		if (enabled)
		{
			registryKey.SetValue("CommandAShot", Command, RegistryValueKind.String);
		}
		else
		{
			registryKey.DeleteValue("CommandAShot", throwOnMissingValue: false);
		}
	}
}

