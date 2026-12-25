using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace CommandAShot.Windows;

public static class HotkeyText
{
	public const string Default = "Ctrl+Shift+A";

	public static bool TryParse(string? text, out Keys keys)
	{
		keys = Keys.None;
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		string[] array = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (array.Length < 2)
		{
			return false;
		}
		Keys keys2 = Keys.None;
		for (int i = 0; i < array.Length - 1; i++)
		{
			switch (array[i].ToLowerInvariant())
			{
			case "ctrl":
			case "control":
				keys2 |= Keys.Control;
				break;
			case "shift":
				keys2 |= Keys.Shift;
				break;
			case "alt":
				keys2 |= Keys.Alt;
				break;
			default:
				return false;
			}
		}
		if (!TryParseKeyName(array[^1], out var key))
		{
			return false;
		}
		Keys keys3 = key & Keys.KeyCode;
		if (keys3 == Keys.None || IsModifier(keys3))
		{
			return false;
		}
		keys = keys2 | keys3;
		if (keys2 != 0)
		{
			return !IsReserved(keys);
		}
		return false;
	}

	private static bool TryParseKeyName(string value, out Keys key)
	{
		key = value switch
		{
			"0" => Keys.D0, 
			"1" => Keys.D1, 
			"2" => Keys.D2, 
			"3" => Keys.D3, 
			"4" => Keys.D4, 
			"5" => Keys.D5, 
			"6" => Keys.D6, 
			"7" => Keys.D7, 
			"8" => Keys.D8, 
			"9" => Keys.D9, 
			"-" => Keys.OemMinus, 
			"=" => Keys.Oemplus, 
			"[" => Keys.OemOpenBrackets, 
			"]" => Keys.OemCloseBrackets, 
			"\\" => Keys.OemPipe, 
			";" => Keys.OemSemicolon, 
			"'" => Keys.OemQuotes, 
			"," => Keys.Oemcomma, 
			"." => Keys.OemPeriod, 
			"/" => Keys.OemQuestion, 
			"`" => Keys.Oemtilde, 
			_ => Keys.None, 
		};
		if (key != 0)
		{
			return true;
		}
		if (value.Length > 0 && value.All(char.IsDigit))
		{
			return false;
		}
		if (Enum.TryParse<Keys>(value, ignoreCase: true, out key))
		{
			key &= Keys.KeyCode;
			if (key != 0)
			{
				return !IsModifier(key);
			}
			return false;
		}
		key = Keys.None;
		return false;
	}

	public static string Format(Keys keys)
	{
		List<string> list = new List<string>();
		if (keys.HasFlag(Keys.Control))
		{
			list.Add("Ctrl");
		}
		if (keys.HasFlag(Keys.Alt))
		{
			list.Add("Alt");
		}
		if (keys.HasFlag(Keys.Shift))
		{
			list.Add("Shift");
		}
		list.Add(KeyName(keys & Keys.KeyCode));
		return string.Join("+", list);
	}

	public static bool IsModifier(Keys key)
	{
		switch (key)
		{
		case Keys.ShiftKey:
		case Keys.ControlKey:
		case Keys.Menu:
		case Keys.LWin:
		case Keys.RWin:
		case Keys.LShiftKey:
		case Keys.RShiftKey:
		case Keys.LControlKey:
		case Keys.RControlKey:
		case Keys.LMenu:
		case Keys.RMenu:
		case Keys.Shift:
		case Keys.Control:
		case Keys.Alt:
			return true;
		default:
			return false;
		}
	}

	public static bool IsReserved(Keys keys)
	{
		Keys keys2 = keys & Keys.KeyCode;
		bool flag = keys.HasFlag(Keys.Alt);
		bool flag2 = keys.HasFlag(Keys.Control);
		bool flag3 = flag;
		if (flag3)
		{
			bool flag4 = ((keys2 == Keys.Tab || keys2 == Keys.Space || keys2 == Keys.F4) ? true : false);
			flag3 = flag4;
		}
		if (flag3)
		{
			return true;
		}
		if (flag2 && keys2 == Keys.Escape)
		{
			return true;
		}
		if (flag2 && flag && keys2 == Keys.Delete)
		{
			return true;
		}
		return false;
	}

	public static uint Modifiers(Keys keys)
	{
		uint num = 0u;
		if (keys.HasFlag(Keys.Alt))
		{
			num |= 1u;
		}
		if (keys.HasFlag(Keys.Control))
		{
			num |= 2u;
		}
		if (keys.HasFlag(Keys.Shift))
		{
			num |= 4u;
		}
		return num | 0x4000u;
	}

	public static uint VirtualKey(Keys keys)
	{
		return (uint)(keys & Keys.KeyCode);
	}

	private static string KeyName(Keys key)
	{
		switch (key)
		{
		case Keys.D0:
		case Keys.D1:
		case Keys.D2:
		case Keys.D3:
		case Keys.D4:
		case Keys.D5:
		case Keys.D6:
		case Keys.D7:
		case Keys.D8:
		case Keys.D9:
			return ((int)(key - 48)).ToString();
		case Keys.OemMinus:
			return "-";
		case Keys.Oemplus:
			return "=";
		case Keys.OemOpenBrackets:
			return "[";
		case Keys.OemCloseBrackets:
			return "]";
		case Keys.OemPipe:
			return "\\";
		case Keys.OemSemicolon:
			return ";";
		case Keys.OemQuotes:
			return "'";
		case Keys.Oemcomma:
			return ",";
		case Keys.OemPeriod:
			return ".";
		case Keys.OemQuestion:
			return "/";
		case Keys.Oemtilde:
			return "`";
		default:
			return key.ToString();
		}
	}
}
