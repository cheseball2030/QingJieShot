using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CommandAShot.Core;

/// <summary>Anonymous lookup only. No account, cookies, contributions, paid retry or persistent caching.</summary>
public sealed class MyMemoryClient
{
	private static readonly HttpClient Shared = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
	private readonly HttpClient _http;
	public MyMemoryClient() => _http = Shared;
	internal MyMemoryClient(HttpMessageHandler handler) => _http = new HttpClient(handler);

	// Preserve URLs, email addresses and token-like strings without including them in a query URL.
	private static readonly Regex Protected = new(
		@"https?://\S+|www\.\S+|[^\s@]+@[^\s@]+|(?:[\w-]+\.)+[a-z]{2,}(?:/\S*)?|\bsk-[\w-]{8,}|\bBearer\s+\S+",
		RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

	public async Task<IReadOnlyDictionary<string, string>> TranslateBlocksAsync(
		IReadOnlyList<TranslationInput> blocks, TranslationTarget target, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		string to = target.Id switch { "zh" => "zh-CN", "zh-Hant" => "zh-TW", _ => target.Id };
		if (!TranslationTargets.All.Any(t => t.Id == target.Id))
			throw new DeepSeekException(DeepSeekErrorKind.Api, "不支持此翻译语言。");
		var output = new Dictionary<string, string>(StringComparer.Ordinal);
		var cache = new Dictionary<string, string>(StringComparer.Ordinal);
		int length = 0;
		foreach (var block in blocks)
		{
			if (string.IsNullOrWhiteSpace(block.Id) || string.IsNullOrWhiteSpace(block.Text) || !output.TryAdd(block.Id, ""))
				throw new DeepSeekException(DeepSeekErrorKind.Api, "文字块为空或编号重复，请重新框选。");
			length += block.Text.Length;
			if (length > 5000) throw new TextTooLongException(5000, length);
		}
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
		timeout.CancelAfter(TimeSpan.FromSeconds(60));
		try
		{
			// Serialize requests. Identical pieces in one selection cost just one lookup.
			foreach (var block in blocks)
			{
				var result = new StringBuilder();
				foreach (var line in block.Text.ReplaceLineEndings("\n").Split('\n'))
				{
					int offset = 0;
					foreach (Match m in Protected.Matches(line))
					{
						await Append(line[offset..m.Index], result).ConfigureAwait(false);
						result.Append(m.Value);
						offset = m.Index + m.Length;
					}
					await Append(line[offset..], result).ConfigureAwait(false);
					result.Append('\n');
				}
				output[block.Id] = result.ToString(0, result.Length - 1);
			}
			timeout.Token.ThrowIfCancellationRequested();
			return output;
		}
		catch (OperationCanceledException) when (!token.IsCancellationRequested)
		{
			throw new DeepSeekException(DeepSeekErrorKind.Timeout, "免费翻译超时，请缩小选区后重试。");
		}
		catch (Exception e) when (e is IOException or HttpRequestException or JsonException)
		{
			token.ThrowIfCancellationRequested();
			throw new DeepSeekException(DeepSeekErrorKind.Network, "免费翻译连接中断或响应不完整，请重试。");
		}

		async Task Append(string fragment, StringBuilder result)
		{
			string text = fragment.Trim();
			string from = Detect(text);
			if (from == to || from == "") { result.Append(fragment); return; }
			int start = fragment.Length - fragment.TrimStart().Length;
			result.Append(fragment, 0, start);
			while (text.Length != 0)
			{
				timeout.Token.ThrowIfCancellationRequested();
				int size = 0, cut = 0, boundary = 0;
				foreach (Rune rune in text.EnumerateRunes())
				{
					size += rune.Utf8SequenceLength;
					if (size > 500) break;
					cut += rune.Utf16SequenceLength;
					if (Rune.IsWhiteSpace(rune) || Rune.IsPunctuation(rune)) boundary = cut;
				}
				if (cut < text.Length && boundary > cut / 2) cut = boundary;
				string piece = text[..cut];
				if (!cache.TryGetValue(piece, out string translated))
				{
					if (cache.Count >= 100) throw new DeepSeekException(DeepSeekErrorKind.Api, "免费翻译段落过多，请缩小选区。");
					translated = await Lookup(piece, from, to, timeout.Token).ConfigureAwait(false);
					cache[piece] = translated;
				}
				result.Append(translated);
				text = text[cut..];
				if (text.Length > 0 && to is not ("zh-CN" or "zh-TW" or "ja")) result.Append(' ');
			}
			result.Append(fragment[fragment.TrimEnd().Length..]);
		}
	}

	private static string Detect(string text)
	{
		int han = 0, latin = 0, russian = 0;
		foreach (char c in text)
		{
			if (c is >= '\u3041' and <= '\u30ff' or >= '\uff66' and <= '\uff9f') return "ja";
			if (c is >= '\uac00' and <= '\ud7af' or >= '\u3130' and <= '\u318f') return "ko";
			if (c is >= '\u0400' and <= '\u04ff') russian++;
			else if (c is >= '\u3400' and <= '\u9fff') han++;
			else if (char.IsLetter(c)) latin++;
		}
		if (russian > han && russian >= latin) return "ru";
		if (han != 0 && han * 3 >= latin) return "zh-CN";
		return latin + han + russian == 0 ? "" : "en";
	}

	private static DeepSeekException Quota() => new(DeepSeekErrorKind.RateLimit, "MyMemory 免费额度或频率已达上限，请稍后重试。");

	private async Task<string> Lookup(string text, string from, string to, CancellationToken token)
	{
		string url = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(text)
			+ "&langpair=" + Uri.EscapeDataString(from + "|" + to);
		using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
		if (response.StatusCode == HttpStatusCode.TooManyRequests) throw Quota();
		if (response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout)
			throw new DeepSeekException(DeepSeekErrorKind.Timeout, "MyMemory 请求超时，请稍后重试。");
		if (!response.IsSuccessStatusCode)
			throw new DeepSeekException(DeepSeekErrorKind.Api, "MyMemory 暂时不可用，请稍后重试。");
		using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
		using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
		var root = doc.RootElement;
		if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
		string status = root.TryGetProperty("responseStatus", out var code) ? code.ToString() : "";
		if (status == "429" || (root.TryGetProperty("quotaFinished", out var quota) && quota.ValueKind == JsonValueKind.True))
			throw Quota();
		if (status != "200" || !root.TryGetProperty("responseData", out var data) || data.ValueKind != JsonValueKind.Object
			|| !data.TryGetProperty("translatedText", out var translated) || translated.ValueKind != JsonValueKind.String)
			throw new DeepSeekException(DeepSeekErrorKind.Api, "免费翻译未返回完整译文，请检查语言或重试。");
		string value = WebUtility.HtmlDecode(translated.GetString()).Trim();
		if (value.StartsWith("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase)) throw Quota();
		if (value.Length == 0 || value.StartsWith("INVALID SOURCE", StringComparison.OrdinalIgnoreCase)
			|| value.StartsWith("INVALID TARGET", StringComparison.OrdinalIgnoreCase)
			|| value.StartsWith("PLEASE SELECT TWO DISTINCT LANGUAGES", StringComparison.OrdinalIgnoreCase))
			throw new DeepSeekException(DeepSeekErrorKind.Empty, "没有有效译文，请检查目标语言。");
		return value;
	}
}
