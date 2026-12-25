using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CommandAShot.Windows;

internal static class Program
{
	private const string MutexName = "Local\\CommandAShot.Windows.SingleInstance";

	[STAThread]
	private static int Main(string[] args)
	{
		if (args.Length == 1 && args[0] == "--translate-local")
			return ChromeTranslation.RunWorker();

		// Register the earliest possible crash logger: a failure inside WinForms
		// initialization would otherwise kill the process with no error UI and no log.
		StartupDiagnostics.InstallAppDomainHandler();
		try
		{
			// Must run before ApplicationConfiguration.Initialize(): EnableVisualStyles
			// needs a writable %TEMP%, and in restricted contexts it is not writable.
			StartupDiagnostics.EnsureUsableTemp(args);
			return Run(args);
		}
		catch (Exception ex)
		{
			StartupDiagnostics.ReportFatal(ex, args);
			return 1;
		}
	}

	private static int Run(string[] args)
	{
		if (args.Any((string arg) => arg.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
		{
			InitializeWinForms(args);
			return SelfTest.RunAsync(args).GetAwaiter().GetResult();
		}
		if (args.Any((string arg) => arg.Equals("--diagnose", StringComparison.OrdinalIgnoreCase)))
		{
			InitializeWinForms(args);
			return Diagnostics.Run(args);
		}
		if (args.Any((string arg) => arg.StartsWith("--ui-preview", StringComparison.OrdinalIgnoreCase)))
		{
			InitializeWinForms(args);
			return UiPreview.Run(args);
		}
		if (args.Any((string arg) => arg.StartsWith("--ocr-preview", StringComparison.OrdinalIgnoreCase)))
		{
			InitializeWinForms(args);
			return OcrPreview.Run(args);
		}
		if (args.Any((string arg) => arg.StartsWith("--toolbar-preview", StringComparison.OrdinalIgnoreCase)))
		{
			InitializeWinForms(args);
			return ToolbarPreview.Run(args);
		}
		InitializeWinForms(args);
		Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
		Application.ThreadException += delegate(object _, ThreadExceptionEventArgs e)
		{
			ShowError(e.Exception);
		};
		AppDomain.CurrentDomain.UnhandledException += delegate(object _, UnhandledExceptionEventArgs e)
		{
			ShowError(e.ExceptionObject as Exception);
		};
		Mutex? mutex = null;
		bool createdNew = true;
		try
		{
			mutex = new Mutex(initiallyOwned: true, "Local\\CommandAShot.Windows.SingleInstance", out createdNew);
		}
		catch (Exception ex)
		{
			// Most likely an existing instance was created with a different privilege
			// level (e.g. "run as administrator") and its mutex cannot be opened from
			// this token. Never crash on it.
			StartupDiagnostics.WriteLog(ex, args, "CreateSingleInstanceMutex");
			ShowAlreadyRunning(mutexAccessDenied: true);
			return 0;
		}
		try
		{
			if (!createdNew)
			{
				ShowAlreadyRunning(mutexAccessDenied: false);
				return 0;
			}
			using var context = new AppContext();
			Application.Run(context);
			return 0;
		}
		catch (Exception ex)
		{
			ShowError(ex);
			return 1;
		}
		finally
		{
			mutex?.Dispose();
		}
	}

	/// <summary>
	/// Runs the generated WinForms initialization but never lets it kill the process.
	/// If visual styles cannot be enabled (e.g. no writable temp), continue without them.
	/// </summary>
	private static void InitializeWinForms(string[] args)
	{
		try
		{
			ApplicationConfiguration.Initialize();
		}
		catch (Exception ex)
		{
			StartupDiagnostics.WriteLog(ex, args, "ApplicationConfiguration.Initialize");
			try
			{
				Application.SetCompatibleTextRenderingDefault(false);
			}
			catch (Exception)
			{
			}
			try
			{
				Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
			}
			catch (Exception)
			{
			}
		}
	}

	private static void ShowAlreadyRunning(bool mutexAccessDenied)
	{
		try
		{
			string text = mutexAccessDenied
				? "检测到另一个 Command A Shot 正在运行，但权限级别不同（很可能是在「以管理员身份运行」下启动的实例）。\n\n请先在任务管理器结束所有 CommandAShot 进程，再正常双击启动。\n\n提示：本程序不需要管理员权限。"
				: "Command A Shot 已经在运行。\n\n请在托盘区找到它的图标（可能在隐藏的图标里），用托盘菜单退出后再试。";
			MessageBox.Show(text, "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
		}
		catch (Exception)
		{
		}
	}

	private static void ShowError(Exception? ex)
	{
		string? text = StartupDiagnostics.WriteLog(ex, null, "Unhandled");
		string text2 = ((ex == null) ? "未知错误" : (ex.GetType().Name + ": " + ex.Message));
		try
		{
			MessageBox.Show("Command A Shot 遇到错误，操作已停止。\n\n" + text2 + (string.IsNullOrEmpty(text) ? string.Empty : ("\n\n日志：" + text)) + "\n\n没有上传截图或识别文字；如可复现，请把操作步骤告诉开发者。", "Command A Shot", MessageBoxButtons.OK, MessageBoxIcon.Hand);
		}
		catch (Exception)
		{
		}
	}
}

