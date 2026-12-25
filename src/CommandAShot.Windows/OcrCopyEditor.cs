using System;
using System.Drawing;
using System.Windows.Forms;

namespace CommandAShot.Windows;

/// <summary>可在复制前校对或精确选取片段。编辑副本不修改原图行框和翻译输入。</summary>
internal sealed class OcrCopyEditor : TextBox
{
	private readonly Func<bool, bool> _copy;
	private readonly ContextMenuStrip _menu = new ContextMenuStrip { ShowImageMargin = false };

	public OcrCopyEditor(string text, Font font, Func<bool, bool> copy)
	{
		_copy = copy;
		Font = font;
		AccessibleName = "编辑识别文字副本";
		BackColor = Color.White;
		ForeColor = Color.FromArgb(26, 26, 26);
		BorderStyle = BorderStyle.None;
		Multiline = true;
		AcceptsReturn = true;
		WordWrap = true;
		ScrollBars = ScrollBars.Vertical;
		MaxLength = 0;
		HideSelection = false;
		Text = text.ReplaceLineEndings();
		_menu.Items.Add("撤销", null, (_, _) => Undo());
		_menu.Items.Add("剪切", null, (_, _) => CutSelection());
		_menu.Items.Add("复制", null, (_, _) => _copy(false));
		_menu.Items.Add("合并复制", null, (_, _) => _copy(true));
		_menu.Items.Add("粘贴", null, (_, _) => Paste());
		_menu.Items.Add("全选", null, (_, _) => SelectAll());
		ContextMenuStrip = _menu;
	}

	private void CutSelection()
	{
		if (SelectionLength > 0 && _copy(false))
			SelectedText = string.Empty;
	}

	// 保持与面板相同的剪贴板隐私标记，涵盖原生菜单及备用快捷键。
	protected override void WndProc(ref Message m)
	{
		const int WM_COPY = 0x0301, WM_CUT = 0x0300;
		if (m.Msg == WM_COPY) _copy(false);
		else if (m.Msg == WM_CUT) CutSelection();
		else base.WndProc(ref m);
	}

	protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
	{
		switch (keyData)
		{
		case Keys.Control | Keys.C:
		case Keys.Control | Keys.Insert:
			_copy(false);
			return true;
		case Keys.Control | Keys.Shift | Keys.C:
			_copy(true);
			return true;
		case Keys.Control | Keys.X:
		case Keys.Shift | Keys.Delete:
			CutSelection();
			return true;
		default:
			return base.ProcessCmdKey(ref msg, keyData);
		}
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing) _menu.Dispose();
		base.Dispose(disposing);
	}
}
