using System;
using System.Drawing;
using System.IO;

namespace CommandAShot.Windows;

internal static class AppIcon
{
	// Use the same multi-resolution resource as Explorer, including the small
	// 125% and 150% tray sizes. A framework-hosted build keeps it in the DLL.
	public static Icon Create(int size)
	{
		var path = Environment.ProcessPath;
		if (path == null || Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
			path = Path.Combine(System.AppContext.BaseDirectory, typeof(AppIcon).Assembly.GetName().Name + ".dll");
		return Icon.ExtractIcon(path, 0, size) ?? (Icon)SystemIcons.Application.Clone();
	}
}
