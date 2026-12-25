using System;
using System.Drawing;
using System.Windows.Forms;

namespace CommandAShot.Windows;

public sealed class HotkeyWindow : Form
{
	private const int HotkeyId = 16723;

	private bool _registered;
	internal bool Registered => _registered;

	public event Action? Pressed;

	public HotkeyWindow()
	{
		base.FormBorderStyle = FormBorderStyle.None;
		base.ShowInTaskbar = false;
		base.StartPosition = FormStartPosition.Manual;
		base.Size = new Size(1, 1);
		base.Location = new Point(-32000, -32000);
		_ = base.Handle;
	}

	public bool Register(Keys keys)
	{
		Unregister();
		if (!base.IsHandleCreated)
		{
			_ = base.Handle;
		}
		return _registered = NativeMethods.RegisterHotKey(base.Handle, 16723, HotkeyText.Modifiers(keys), HotkeyText.VirtualKey(keys));
	}

	public void Unregister()
	{
		if (_registered)
		{
			NativeMethods.UnregisterHotKey(base.Handle, 16723);
			_registered = false;
		}
	}

	protected override void WndProc(ref Message m)
	{
		if (m.Msg == 786 && ((IntPtr)m.WParam).ToInt32() == 16723)
		{
			this.Pressed?.Invoke();
		}
		else
		{
			base.WndProc(ref m);
		}
	}

	protected override void Dispose(bool disposing)
	{
		Unregister();
		base.Dispose(disposing);
	}
}
