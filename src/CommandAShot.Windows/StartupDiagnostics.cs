using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CommandAShot.Windows;

/// <summary>
/// Startup robustness helpers.
///
/// Why this exists: <c>Application.EnableVisualStyles()</c> (called from the generated
/// <c>ApplicationConfiguration.Initialize()</c>) writes a temporary activation-context file
/// into <c>%TEMP%</c>. When the process runs with a restricted token (sandbox, "run in a
/// restricted context", some AV/EDR launchers) that write is denied and the app dies with
/// an unhandled <see cref="UnauthorizedAccessException"/> BEFORE any window or error
/// handler exists - the user only sees "the program doesn't open".
///
/// Fix: before WinForms initializes, probe <c>%TEMP%</c>; if it is not writable, point
/// TEMP/TMP at a folder this process can write to. Also keep a crash log that is written
/// from the earliest possible moment, so a future startup failure is diagnosable.
/// </summary>
internal static class StartupDiagnostics
{
	private const string AppFolderName = "CommandAShot";

	private const string LogFileName = "startup-crash.log";

	private static readonly object Gate = new object();

	private static bool _appDomainHooked;

	public static void InstallAppDomainHandler()
	{
		if (_appDomainHooked)
		{
			return;
		}
		_appDomainHooked = true;
		try
		{
			AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
			{
				WriteLog(e.ExceptionObject as Exception, null, "AppDomain.UnhandledException");
			};
		}
		catch (Exception)
		{
		}
	}

	/// <summary>
	/// Makes sure Path.GetTempPath() (and thus WinForms theming) can create files.
	/// </summary>
	public static void EnsureUsableTemp(string[]? args)
	{
		string? originalTemp = SafeTempPath();
		if (IsDirectoryWritable(originalTemp))
		{
			return;
		}
		string[] candidates = new string[]
		{
			Path.Combine(LocalAppData(), AppFolderName, "tmp"),
			Path.Combine(RoamingAppData(), AppFolderName, "tmp"),
			Path.Combine(System.AppContext.BaseDirectory ?? ".", "tmp"),
			Path.Combine(Environment.CurrentDirectory ?? ".", ".commandashot-tmp"),
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".commandashot-tmp"),
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppFolderName, "tmp")
		};
		foreach (string candidate in candidates)
		{
			try
			{
				if (string.IsNullOrWhiteSpace(candidate))
				{
					continue;
				}
				Directory.CreateDirectory(candidate);
				if (!IsDirectoryWritable(candidate))
				{
					continue;
				}
				Environment.SetEnvironmentVariable("TEMP", candidate, EnvironmentVariableTarget.Process);
				Environment.SetEnvironmentVariable("TMP", candidate, EnvironmentVariableTarget.Process);
				WriteLog(new IOException("default TEMP is not writable (" + originalTemp + "); switched temp to: " + candidate), args, "EnsureUsableTemp");
				return;
			}
			catch (Exception)
			{
			}
		}
		WriteLog(new IOException("no writable temp folder found; original TEMP=" + originalTemp), args, "EnsureUsableTemp");
	}

	public static bool IsDirectoryWritable(string? directory)
	{
		if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
		{
			return false;
		}
		string text = Path.Combine(directory, "cas-write-probe-" + Guid.NewGuid().ToString("N") + ".tmp");
		try
		{
			using (FileStream fileStream = new FileStream(text, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				fileStream.WriteByte(1);
			}
			File.Delete(text);
			return true;
		}
		catch (Exception)
		{
			return false;
		}
	}

	public static string? WriteLog(Exception? exception, string[]? args, string stage)
	{
		string text = BuildLogText(exception, args, stage);
		lock (Gate)
		{
			string[] candidates = new string[]
			{
				Path.Combine(LocalAppData(), AppFolderName, LogFileName),
				Path.Combine(RoamingAppData(), AppFolderName, LogFileName),
				Path.Combine(System.AppContext.BaseDirectory ?? ".", LogFileName),
				Path.Combine(Environment.CurrentDirectory ?? ".", LogFileName),
				Path.Combine(Path.GetTempPath(), "CommandAShot-" + LogFileName),
				Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppFolderName, LogFileName)
			};
			foreach (string candidate in candidates)
			{
				try
				{
					string? directoryName = Path.GetDirectoryName(candidate);
					if (!string.IsNullOrEmpty(directoryName))
					{
						Directory.CreateDirectory(directoryName);
					}
					File.AppendAllText(candidate, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
					return candidate;
				}
				catch (Exception)
				{
				}
			}
		}
		return null;
	}

	public static string? ReportFatal(Exception exception, string[]? args)
	{
		string? text = WriteLog(exception, args, "Fatal");
		try
		{
			MessageBox.Show("Command A Shot 启动失败。\n\n" + exception.GetType().Name + ": " + exception.Message + (string.IsNullOrEmpty(text) ? string.Empty : ("\n\n已写入日志：\n" + text)), "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Hand);
		}
		catch (Exception)
		{
		}
		return text;
	}

	private static string BuildLogText(Exception? exception, string[]? args, string stage)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine(DateTimeOffset.Now.ToString("O"));
		stringBuilder.AppendLine("stage: " + stage);
		try
		{
			stringBuilder.AppendLine("version: " + (typeof(StartupDiagnostics).Assembly.GetName().Version?.ToString() ?? "unknown"));
			stringBuilder.AppendLine("os: " + Environment.OSVersion.VersionString + " (" + Environment.OSVersion.Version.Build + ")");
			stringBuilder.AppendLine("64bit: " + Environment.Is64BitProcess);
			stringBuilder.AppendLine("exe: " + (Environment.ProcessPath ?? "unknown"));
			stringBuilder.AppendLine("args: " + ((args == null || args.Length == 0) ? "(none)" : string.Join(" ", args)));
			stringBuilder.AppendLine("temp: " + SafeTempPath() + " writable=" + IsDirectoryWritable(SafeTempPath()));
			stringBuilder.AppendLine("tempEnv: TEMP=" + (Environment.GetEnvironmentVariable("TEMP") ?? "") + " TMP=" + (Environment.GetEnvironmentVariable("TMP") ?? ""));
			stringBuilder.AppendLine("localAppData: " + LocalAppData());
			stringBuilder.AppendLine("cwd: " + Environment.CurrentDirectory);
			stringBuilder.AppendLine("user: " + Environment.UserDomainName + "\\" + Environment.UserName);
		}
		catch (Exception)
		{
		}
		if (exception != null)
		{
			stringBuilder.AppendLine(exception.ToString());
		}
		stringBuilder.AppendLine("---");
		return stringBuilder.ToString();
	}

	private static string SafeTempPath()
	{
		try
		{
			return Path.GetTempPath();
		}
		catch (Exception)
		{
			return string.Empty;
		}
	}

	private static string LocalAppData()
	{
		try
		{
			return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		}
		catch (Exception)
		{
			return Environment.CurrentDirectory ?? ".";
		}
	}

	private static string RoamingAppData()
	{
		try
		{
			return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
		}
		catch (Exception)
		{
			return LocalAppData();
		}
	}
}

