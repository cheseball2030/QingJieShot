using System;
using System.Collections.Generic;
using System.Linq;

namespace CommandAShot.Core;

public static class TranslationTargets
{
	public static readonly TranslationTarget Chinese = new TranslationTarget("zh", "中文（简体）", "Simplified Chinese");

	public static IReadOnlyList<TranslationTarget> All { get; } = new TranslationTarget[]
	{
		Chinese,
		new("en", "英语", "English"),
		new("zh-Hant", "中文（繁体）", "Traditional Chinese"),
		new("ja", "日语", "Japanese"),
		new("ko", "韩语", "Korean"),
		new("ru", "俄语", "Russian"),
		new("fr", "法语", "French"),
		new("de", "德语", "German"),
		new("es", "西班牙语", "Spanish")
	};

	public static TranslationTarget Find(string? id)
	{
		return All.FirstOrDefault((TranslationTarget t) => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Chinese;
	}

	// Decide once per region, keeping mixed labels and sentences in the same language.
	public static TranslationTarget Resolve(string? id, bool smart, IEnumerable<TranslationInput> lines)
	{
		var target = Find(id);
		if (!smart || target != Chinese) return target;
		int han = 0, other = 0;
		foreach (var line in lines)
		foreach (char c in line.Text)
		{
			if (c is >= '\u3040' and <= '\u30ff' or >= '\uac00' and <= '\ud7af') return Chinese;
			if (c is >= '\u3400' and <= '\u9fff' or >= '\uf900' and <= '\ufaff') han++;
			else if (char.IsLetter(c)) other++;
		}
		return han > 0 && 2 * han >= other ? Find("en") : Chinese;
	}

}
