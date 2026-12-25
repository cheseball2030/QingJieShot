using System.Runtime.InteropServices;

namespace CommandAShot.Windows;

internal static class NativeMethods
{
	public struct NativePoint
	{
		public int X;

		public int Y;
	}

	public const int WmHotkey = 786;

	public const uint ModAlt = 1u;

	public const uint ModControl = 2u;

	public const uint ModShift = 4u;

	public const uint ModWin = 8u;

	public const uint ModNoRepeat = 16384u;

	public const int DwmwaUseImmersiveDarkMode = 20;

	public const uint MonitorDefaultToNearest = 2u;

	public const int MdtEffectiveDpi = 0;

	[DllImport("user32.dll", SetLastError = true)]
	public static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

	[DllImport("user32.dll", SetLastError = true)]
	public static extern bool UnregisterHotKey(nint hWnd, int id);

	[DllImport("user32.dll")]
	public static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	public static extern bool SetForegroundWindow(nint hWnd);

	[DllImport("user32.dll", SetLastError = true)]
	public static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

	[DllImport("user32.dll")]
	public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

	[DllImport("user32.dll")]
	public static extern bool BringWindowToTop(nint hWnd);

	[DllImport("user32.dll")]
	public static extern nint SetFocus(nint hWnd);

	[DllImport("kernel32.dll")]
	public static extern uint GetCurrentThreadId();

	[DllImport("user32.dll", SetLastError = true)]
	public static extern bool DestroyIcon(nint hIcon);

	[DllImport("user32.dll")]
	public static extern bool IsWindow(nint hWnd);

	[DllImport("dwmapi.dll")]
	public static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

	[DllImport("user32.dll")]
	public static extern nint MonitorFromPoint(NativePoint point, uint flags);

	[DllImport("shcore.dll")]
	public static extern int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);
}
