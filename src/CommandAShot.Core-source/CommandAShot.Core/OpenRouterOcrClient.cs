using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CommandAShot.Core;

public sealed class OpenRouterOcrClient
{
	public const string DefaultModel = "google/gemini-2.5-flash";

	private const string Prompt = "Extract all visible text from the image exactly as it appears. Preserve line breaks. Do not translate. Do not add commentary or markdown fences. If there is no text, return an empty string.";

	private static readonly Uri DefaultEndpoint = new Uri("https://openrouter.ai/api/v1/");

	private readonly HttpClient _http;

	private readonly Uri _endpoint;

	public OpenRouterOcrClient()
		: this(CreateHandler(), DefaultEndpoint)
	{
	}

	internal OpenRouterOcrClient(HttpMessageHandler handler, Uri endpoint)
	{
		_endpoint = endpoint;
		_http = new HttpClient(handler)
		{
			Timeout = TimeSpan.FromSeconds(30.0)
		};
	}

	public async Task ValidateKeyAsync(string apiKey, CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(apiKey))
		{
			throw new OpenRouterOcrException(OpenRouterOcrErrorKind.NoKey, "未配置 OpenRouter Key。");
		}
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, new Uri(_endpoint, "key"));
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
		request.Headers.TryAddWithoutValidation("X-Title", "Command A Shot");
		HttpResponseMessage response;
		try
		{
			response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (HttpRequestException ex2)
		{
			throw new OpenRouterOcrException(OpenRouterOcrErrorKind.Network, "无法连接 OpenRouter：" + ex2.Message, null, ex2);
		}
		using (response)
		{
			string body = await response.Content.ReadAsStringAsync(cancellationToken);
			if (response.IsSuccessStatusCode)
			{
				return;
			}
			string value = ExtractErrorMessage(body);
			HttpStatusCode statusCode = response.StatusCode;
			OpenRouterOcrErrorKind openRouterOcrErrorKind = ((statusCode >= HttpStatusCode.InternalServerError) ? OpenRouterOcrErrorKind.Server : (statusCode switch
			{
				HttpStatusCode.Unauthorized => OpenRouterOcrErrorKind.Auth, 
				HttpStatusCode.PaymentRequired => OpenRouterOcrErrorKind.Credits, 
				HttpStatusCode.TooManyRequests => OpenRouterOcrErrorKind.RateLimit, 
				_ => OpenRouterOcrErrorKind.Unknown, 
			}));
			string message = ((openRouterOcrErrorKind == OpenRouterOcrErrorKind.Auth) ? "OpenRouter 不认这个 Key（user not found）。请确认它是 OpenRouter Key（通常以 sk-or-v1- 开头），不是 DeepSeek Key，且没有撤销/复制不全。" : $"OpenRouter Key 校验失败（{response.StatusCode}）：{value}");
			throw new OpenRouterOcrException(openRouterOcrErrorKind, message, response.StatusCode);
		}
	}

	public async Task<OpenRouterOcrResult> RecognizeAsync(byte[] png, string model, string apiKey, CancellationToken cancellationToken)
	{
		if (png == null || png.Length == 0)
		{
			throw new ArgumentException("图片为空。", "png");
		}
		if (string.IsNullOrWhiteSpace(apiKey))
		{
			throw new OpenRouterOcrException(OpenRouterOcrErrorKind.NoKey, "未配置 OpenRouter Key。请先在云端 OCR 设置里保存 Key。");
		}
		model = (string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim());
		Stopwatch stopwatch = Stopwatch.StartNew();
		var value = new
		{
			model = model,
			messages = new[]
			{
				new
				{
					role = "user",
					content = new object[2]
					{
						new
						{
							type = "text",
							text = Prompt
						},
						new
						{
							type = "image_url",
							image_url = new
							{
								url = "data:image/png;base64," + Convert.ToBase64String(png)
							}
						}
					}
				}
			},
			temperature = 0,
			max_tokens = 4096,
			stream = false
		};
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, new Uri(_endpoint, "chat/completions"));
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
		request.Headers.TryAddWithoutValidation("X-Title", "Command A Shot");
		request.Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
		HttpResponseMessage response;
		try
		{
			response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (HttpRequestException ex2)
		{
			throw new OpenRouterOcrException(OpenRouterOcrErrorKind.Network, "无法连接 OpenRouter：" + ex2.Message, null, ex2);
		}
		using (response)
		{
			string text = await response.Content.ReadAsStringAsync(cancellationToken);
			if (!response.IsSuccessStatusCode)
			{
				string text2 = ExtractErrorMessage(text);
				HttpStatusCode statusCode = response.StatusCode;
				OpenRouterOcrErrorKind openRouterOcrErrorKind = ((statusCode >= HttpStatusCode.InternalServerError) ? OpenRouterOcrErrorKind.Server : (statusCode switch
				{
					HttpStatusCode.Unauthorized => OpenRouterOcrErrorKind.Auth, 
					HttpStatusCode.PaymentRequired => OpenRouterOcrErrorKind.Credits, 
					HttpStatusCode.TooManyRequests => OpenRouterOcrErrorKind.RateLimit, 
					_ => OpenRouterOcrErrorKind.Unknown, 
				}));
				OpenRouterOcrErrorKind openRouterOcrErrorKind2 = openRouterOcrErrorKind;
				throw new OpenRouterOcrException(openRouterOcrErrorKind2, openRouterOcrErrorKind2 switch
				{
					OpenRouterOcrErrorKind.Auth => "OpenRouter 不认这个 Key（user not found）：" + text2 + "\n请确认它是 OpenRouter Key（通常以 sk-or-v1- 开头），不是 DeepSeek Key，且没有撤销/复制不全。", 
					OpenRouterOcrErrorKind.Credits => "OpenRouter 余额不足或该 Key 没有额度。请到 OpenRouter 充值/换 Key。", 
					_ => $"OpenRouter OCR 失败（{response.StatusCode}）：{text2}", 
				}, response.StatusCode);
			}
			string text3;
			try
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(text);
				text3 = ExtractContent(jsonDocument.RootElement);
			}
			catch (JsonException inner)
			{
				throw new OpenRouterOcrException(OpenRouterOcrErrorKind.Unknown, "OpenRouter 返回了无法解析的 JSON。", response.StatusCode, inner);
			}
			if (string.IsNullOrWhiteSpace(text3))
			{
				throw new OpenRouterOcrException(OpenRouterOcrErrorKind.Empty, "OpenRouter 没有从这张图里识别出文字。", response.StatusCode);
			}
			return new OpenRouterOcrResult(text3.Trim(), model, stopwatch.ElapsedMilliseconds);
		}
	}

	private static string ExtractContent(JsonElement root)
	{
		if (!root.TryGetProperty("choices", out var value) || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
		{
			return string.Empty;
		}
		JsonElement value2;
		JsonElement jsonElement = (value[0].TryGetProperty("message", out value2) ? value2 : default(JsonElement));
		if (jsonElement.ValueKind != JsonValueKind.Object || !jsonElement.TryGetProperty("content", out var value3))
		{
			return string.Empty;
		}
		if (value3.ValueKind == JsonValueKind.String)
		{
			return value3.GetString() ?? string.Empty;
		}
		if (value3.ValueKind == JsonValueKind.Array)
		{
			StringBuilder stringBuilder = new StringBuilder();
			foreach (JsonElement item in value3.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("text", out var value4) && value4.ValueKind == JsonValueKind.String)
				{
					if (stringBuilder.Length > 0)
					{
						stringBuilder.AppendLine();
					}
					stringBuilder.Append(value4.GetString());
				}
			}
			return stringBuilder.ToString();
		}
		return string.Empty;
	}

	private static string ExtractErrorMessage(string body)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(body);
			if (jsonDocument.RootElement.TryGetProperty("error", out var value) && value.TryGetProperty("message", out var value2) && value2.ValueKind == JsonValueKind.String)
			{
				return value2.GetString() ?? "未知错误";
			}
		}
		catch (JsonException)
		{
		}
		return "服务未返回错误详情";
	}

	private static SocketsHttpHandler CreateHandler()
	{
		return new SocketsHttpHandler
		{
			AutomaticDecompression = (DecompressionMethods.GZip | DecompressionMethods.Deflate)
		};
	}
}
