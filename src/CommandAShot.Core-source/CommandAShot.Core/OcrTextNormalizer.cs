using System.Text;

namespace CommandAShot.Core;

public static class OcrTextNormalizer
{
	public static string Normalize(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return string.Empty;
		}
		string text2 = text.Replace("\r\n", "\n").Replace('\r', '\n');
		string[] array = text2.Split('\n');
		StringBuilder stringBuilder = new StringBuilder(text2.Length);
		int num = 0;
		string[] array2 = array;
		for (int i = 0; i < array2.Length; i++)
		{
			string text3 = array2[i].TrimEnd().Replace("\u200b", string.Empty);
			if (text3.Trim().Length == 0)
			{
				num++;
				if (num <= 1)
				{
					stringBuilder.Append('\n');
				}
			}
			else
			{
				num = 0;
				stringBuilder.Append(text3).Append('\n');
			}
		}
		return stringBuilder.ToString().Trim('\n').Trim();
	}

	public static bool ContainsChinese(string? text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return false;
		}
		foreach (char c in text)
		{
			if (c >= '一' && c <= '鿿')
			{
				return true;
			}
		}
		return false;
	}
}
