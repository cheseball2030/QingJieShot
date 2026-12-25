using System;
using System.IO;
using System.Text;

namespace CommandAShot.Windows;

internal static class ErrorLog
{
	public static string Write(Exception exception, string stage)
	{
		try
		{
			string text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CommandAShot");
			Directory.CreateDirectory(text);
			string text2 = Path.Combine(text, "last-error.log");
			string contents = $"{DateTimeOffset.Now:O}\nstage: {stage}\n{exception}\n";
			File.WriteAllText(text2, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			return text2;
		}
		catch (Exception)
		{
			return string.Empty;
		}
	}

	public static string MessageSuffix(Exception exception, string stage)
	{
		string text = Write(exception, stage);
		if (!string.IsNullOrEmpty(text))
		{
			return "\n\n诊断日志：" + text;
		}
		return string.Empty;
	}
}
