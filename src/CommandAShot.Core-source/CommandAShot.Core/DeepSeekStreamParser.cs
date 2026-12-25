using System;
using System.Text.Json;

namespace CommandAShot.Core;

public static class DeepSeekStreamParser
{
	public static string? ParseDelta(string line)
	{
		if (line == null)
		{
			return null;
		}
		if (!line.StartsWith("data:", StringComparison.Ordinal))
		{
			return null;
		}
		string text = line;
		string text2 = text.Substring(5, text.Length - 5).Trim();
		if (text2.Length == 0 || text2 == "[DONE]")
		{
			return null;
		}
		using (JsonDocument jsonDocument = JsonDocument.Parse(text2))
		{
			text = ((jsonDocument.RootElement.TryGetProperty("choices", out var value) && value.ValueKind == JsonValueKind.Array && value.GetArrayLength() != 0) ? ((value[0].TryGetProperty("delta", out var value2) && value2.TryGetProperty("content", out var value3) && value3.ValueKind == JsonValueKind.String) ? value3.GetString() : null) : null);
		}
		return text;
	}

	public static bool IsDone(string line)
	{
		if (line != null && line.StartsWith("data:", StringComparison.Ordinal))
		{
			return line.Substring(5, line.Length - 5).Trim() == "[DONE]";
		}
		return false;
	}

	public static string? ParseErrorMessage(string body)
	{
		if (string.IsNullOrWhiteSpace(body))
		{
			return null;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(body);
			if (jsonDocument.RootElement.TryGetProperty("error", out var value) && value.TryGetProperty("message", out var value2) && value2.ValueKind == JsonValueKind.String)
			{
				string @string = value2.GetString();
				return (@string == null) ? null : ((@string.Length > 240) ? @string.Substring(0, 240) : @string);
			}
		}
		catch (JsonException)
		{
		}
		return null;
	}
}
