using System.Windows.Forms;

namespace CommandAShot.Windows;

public sealed class HotkeyBox : TextBox
{
	public Keys Value { get; private set; }

	public HotkeyBox()
	{
		base.ReadOnly = true;
		ShortcutsEnabled = false;
		Cursor = Cursors.Hand;
		base.TextAlign = HorizontalAlignment.Left;
	}

	public void SetValue(Keys keys)
	{
		Value = keys;
		Text = ((keys == Keys.None) ? "按下组合键…" : HotkeyText.Format(keys));
	}

	protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
	{
		if (CaptureKey(keyData))
		{
			return true;
		}
		return base.ProcessCmdKey(ref msg, keyData);
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		if (!e.SuppressKeyPress && (e.Modifiers & (Keys.Shift | Keys.Control | Keys.Alt)) != 0 && CaptureKey(e.KeyData))
		{
			e.SuppressKeyPress = true;
			e.Handled = true;
		}
		base.OnKeyDown(e);
	}

	private bool CaptureKey(Keys keyData)
	{
		Keys keys = keyData & Keys.KeyCode;
		if (HotkeyText.IsModifier(keys))
		{
			return true;
		}
		if ((keys == Keys.Tab || keys == Keys.Return || keys == Keys.Escape) ? true : false)
		{
			return false;
		}
		if ((keys == Keys.Back || keys == Keys.Delete) ? true : false)
		{
			SetValue(Keys.None);
			return true;
		}
		if ((keyData & (Keys.Shift | Keys.Control | Keys.Alt)) == 0)
		{
			Text = "需要 Ctrl/Alt/Shift";
			return true;
		}
		if (HotkeyText.TryParse(HotkeyText.Format(keyData & (Keys.KeyCode | Keys.Shift | Keys.Control | Keys.Alt)), out var keys2) && !HotkeyText.IsReserved(keys2))
		{
			SetValue(keys2);
		}
		else
		{
			Text = "无效组合";
			Value = Keys.None;
		}
		return true;
	}
}
