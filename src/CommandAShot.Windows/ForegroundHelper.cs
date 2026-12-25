using System;
using System.Windows.Forms;

namespace CommandAShot.Windows;

public static class ForegroundHelper
{
	public static void Force(Form form)
	{
		form.Activate();
		NativeMethods.SetForegroundWindow(form.Handle);
		uint processId;
		uint windowThreadProcessId = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out processId);
		uint currentThreadId = NativeMethods.GetCurrentThreadId();
		if (windowThreadProcessId != 0 && windowThreadProcessId != currentThreadId)
		{
			NativeMethods.AttachThreadInput(currentThreadId, windowThreadProcessId, fAttach: true);
			try
			{
				NativeMethods.SetForegroundWindow(form.Handle);
				NativeMethods.BringWindowToTop(form.Handle);
				NativeMethods.SetFocus(form.Handle);
			}
			finally
			{
				NativeMethods.AttachThreadInput(currentThreadId, windowThreadProcessId, fAttach: false);
			}
		}
		form.Activate();
		form.BringToFront();
	}

	public static void Restore(nint window)
	{
		if (window != IntPtr.Zero && NativeMethods.IsWindow(window))
		{
			NativeMethods.SetForegroundWindow(window);
		}
	}
}
