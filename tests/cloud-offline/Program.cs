using System.Net;
using System.Reflection;
using System.Text.Json;
using CommandAShot.Core;

static T Create<T>(Handler handler) =>
    (T)Activator.CreateInstance(typeof(T), BindingFlags.NonPublic | BindingFlags.Instance, null,
        new object[] { handler, new Uri("https://offline.invalid/api/") }, null)!;
static void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
    Console.WriteLine("OK  " + label);
}
static string Delta(string text) => "data: " + JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = text } } } }) + "\n";

using var service = new Handler();
var client = Create<DeepSeekClient>(service);
var input = new TranslationInput[] { new("L001", "Hello"), new("L002", "World") };
var lines = "[{\"id\":\"L002\",\"translation\":\"世界\"},{\"id\":\"L001\",\"translation\":\"你好\"}]";
service.Body = Delta(lines[..12]) + Delta(lines[12..]) + "data: [DONE]\n";
var output = await client.TranslateBlocksAsync(input, "test", null, default, TranslationTargets.Find("zh"));
Check(output["L001"] == "你好" && output["L002"] == "世界", "流式翻译按文字块 ID 恢复次序");
Check(!service.Request.Contains("image_url") && service.Request.Contains("Hello"), "翻译请求仅含文字，无图片");
service.Body = Delta("[{\"id\":\"L001\",\"translation\":\"你好\"}]") + "data: [DONE]\n";
try { await client.TranslateBlocksAsync(input, "test", null, default); throw new Exception("missing block accepted"); }
catch (DeepSeekException e) { Check(e.Kind == DeepSeekErrorKind.Api, "拒绝缺行的译文"); }
service.Status = HttpStatusCode.Unauthorized;
service.Body = "{}";
try { await client.TranslateBlocksAsync(input, "test", null, default); throw new Exception("unauthorized accepted"); }
catch (DeepSeekException e) { Check(e.Kind == DeepSeekErrorKind.Auth, "翻译鉴权错误"); }

using var fake = new Handler();
var free = (DeepSeekClient)typeof(DeepSeekClient).GetMethod("CreateFree", BindingFlags.Static | BindingFlags.NonPublic)!
    .Invoke(null, new object[] { fake })!;
static string Chat(string text, string finish = "stop") =>
    JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = text }, finish_reason = finish } } });
string translated = "{\"translations\":" + lines + "}";
fake.Body = Chat(translated);
var mixed = new TranslationInput[] { new("L001", "你好"), new("L002", "World") };
var answer = await free.TranslateBlocksAsync(mixed, "offline", null, default);
Check(answer["L002"] == "世界" && fake.Uris.Single().AbsoluteUri == "https://openrouter.ai/api/v1/chat/completions", "免费翻译地址及行号");
using (var request = JsonDocument.Parse(fake.Request))
{
    var body = request.RootElement;
    var price = body.GetProperty("provider").GetProperty("max_price");
    Check(body.GetProperty("model").GetString() == "openrouter/free" && !body.TryGetProperty("models", out _)
        && price.GetProperty("prompt").GetInt32() == 0 && price.GetProperty("completion").GetInt32() == 0
        && price.GetProperty("request").GetInt32() == 0, "仅允许免费模型及零成本请求");
    Check(body.GetProperty("messages")[1].GetProperty("content").GetString()!.Contains("你好")
        && body.GetProperty("response_format").GetProperty("json_schema").GetProperty("strict").GetBoolean()
        && !fake.Request.Contains("image_url"), "中文原文、严格结构化输出、无图片");
}
static async Task Fails(Func<Task> action, DeepSeekErrorKind kind, string label)
{
    try { await action(); throw new Exception(label + " 未正确拒绝"); }
    catch (DeepSeekException e) { Check(e.Kind == kind && !e.ToString().Contains("FAKE-SECRET"), label); }
}
Task Free() => free.TranslateBlocksAsync(input, "FAKE-SECRET", null, default);
fake.Body = Chat(translated, "length");
await Fails(Free, DeepSeekErrorKind.Api, "拒绝截断结果");
fake.Body = Chat(lines.Replace("L002", "L001"));
await Fails(Free, DeepSeekErrorKind.Api, "拒绝重复行号");
fake.Body = "{\"error\":{\"code\":429,\"message\":\"FAKE-SECRET\"}}";
await Fails(Free, DeepSeekErrorKind.RateLimit, "处理成功状态中的限流异常，隐藏原始响应");
foreach (var (status, kind) in new[] { (401, DeepSeekErrorKind.Auth), (402, DeepSeekErrorKind.Payment),
    (429, DeepSeekErrorKind.RateLimit), (504, DeepSeekErrorKind.Timeout) })
{
    fake.Status = (HttpStatusCode)status;
    int before = fake.Uris.Count;
    await Fails(Free, kind, $"翻译 HTTP {status}");
    Check(fake.Uris.Count == before + 1, "不回退到付费服务");
}
using var canceled = new CancellationTokenSource();
canceled.Cancel();
try { await free.TranslateBlocksAsync(input, "test", null, canceled.Token); throw new Exception("未取消"); }
catch (OperationCanceledException) { Check(true, "调用方取消翻译"); }
service.Status = HttpStatusCode.OK;
service.Body = Delta(translated);
await Fails(() => client.TranslateBlocksAsync(input, "test", null, default), DeepSeekErrorKind.Network, "流式响应缺少结束标记");
service.Body = Delta(translated) + "data: [DONE]\n";
await client.TranslateBlocksAsync(mixed, "test", null, default);
using (var deep = JsonDocument.Parse(service.Request))
    Check(deep.RootElement.GetProperty("model").GetString() == "deepseek-flash"
        && deep.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!.Contains("你好"), "DeepSeek 中文和模型");
var many = Enumerable.Range(0,100).Select(i => new TranslationInput($"L{i:000}", "点")).ToArray();
service.Body = Delta(JsonSerializer.Serialize(new { translations = many.Select(b => new { id = b.Id, translation = "tap" }) })) + "data: [DONE]\n";
var batch = await client.TranslateBlocksAsync(many, "test", null, default);
using (var manyJson = JsonDocument.Parse(service.Request))
    Check(batch.Count == 100 && manyJson.RootElement.GetProperty("max_tokens").GetInt32() >= 2400, "多行短文字预留 JSON 输出长度");

using var lookup = new Handler();
var memory = (MyMemoryClient)Activator.CreateInstance(typeof(MyMemoryClient), BindingFlags.NonPublic | BindingFlags.Instance,
    null, new object[] { lookup }, null)!;
static string Match(string value) => JsonSerializer.Serialize(new { responseStatus = 200, responseData = new { translatedText = value } });
Task<IReadOnlyDictionary<string,string>> Anonymous(string value, string language = "zh") =>
    memory.TranslateBlocksAsync(new[] {new TranslationInput("one", value)}, TranslationTargets.Find(language), default);
lookup.Body = Match("苹果 &amp; 梨");
var anon = await Anonymous("Hello & World\nHello & World\n中文\n123\nhttps://example.org/a?key=FAKE-SECRET");
Check(lookup.Uris.Count == 1 && !lookup.HasAuth && lookup.Uris[0].AbsoluteUri ==
    "https://api.mymemory.translated.net/get?q=Hello%20%26%20World&langpair=en%7Czh-CN", "免密钥、按行去重、保留数字网址和同语种");
Check(anon["one"] == "苹果 & 梨\n苹果 & 梨\n中文\n123\nhttps://example.org/a?key=FAKE-SECRET", "译文还原换行和特殊字符");
foreach(var (phrase, lang) in new[] { ("会议时间","zh-CN"), ("こんにちは","ja"), ("안녕하세요","ko"), ("Привет","ru") })
{
    await Anonymous(phrase, "en");
    Check(lookup.Uris.Last().Query.EndsWith($"langpair={lang}%7Cen"), "自动选择来源 " + lang);
}
lookup.Uris.Clear();
await Anonymous(new string('图', 166) + "🙂文字", "en");
Check(lookup.Uris.Count == 2 && lookup.Uris.All(u =>
    System.Text.Encoding.UTF8.GetByteCount(Uri.UnescapeDataString(u.Query.Split('&')[0][3..])) <= 500), "按 UTF-8 限制切段并保护代理对");
lookup.Body = Match("MYMEMORY WARNING: FAKE-SECRET");
await Fails(() => Anonymous("Example"), DeepSeekErrorKind.RateLimit, "识别匿名额度警告");
lookup.Body = "{\"responseStatus\":200}";
await Fails(() => Anonymous("Example"), DeepSeekErrorKind.Api, "拒绝匿名服务缺失译文");
lookup.Status = HttpStatusCode.TooManyRequests;
await Fails(() => Anonymous("Example"), DeepSeekErrorKind.RateLimit, "匿名服务限流");
lookup.Status = HttpStatusCode.Redirect;
await Fails(() => Anonymous("Example"), DeepSeekErrorKind.Api, "拒绝匿名服务跳转");
lookup.Error = new HttpRequestException("FAKE-SECRET");
await Fails(() => Anonymous("Example"), DeepSeekErrorKind.Network, "网络异常不暴露原文或 URL");
lookup.Error = new TaskCanceledException("FAKE-SECRET");
await Fails(() => Anonymous("Example"), DeepSeekErrorKind.Timeout, "匿名服务超时");

var cloud = Create<OpenRouterOcrClient>(service);
service.Status = HttpStatusCode.OK;
await cloud.ValidateKeyAsync("test", default);
Check(service.Path == "/api/key", "云识别配置验证");
service.Body = "{\"choices\":[{\"message\":{\"content\":\"测试文本\"}}]}";
var result = await cloud.RecognizeAsync(new byte[] {1, 2, 3}, "", "test", default);
Check(result.Text == "测试文本" && service.Path == "/api/chat/completions", "解析云端识别文本");
Check(result.Model == OpenRouterOcrClient.DefaultModel && service.Request.Contains("data:image/png;base64,AQID"), "默认模型和图片载荷");
service.Status = HttpStatusCode.PaymentRequired;
try { await cloud.RecognizeAsync(new byte[] { 1 }, "", "test", default); throw new Exception("no credit accepted"); }
catch (OpenRouterOcrException e) { Check(e.Kind == OpenRouterOcrErrorKind.Credits, "云端识别额度错误"); }

sealed class Handler : HttpMessageHandler
{
    public List<Uri> Uris = new();
    public bool HasAuth;
    public Exception? Error;
    public string Body = "", Request = "", Path = "";
    public HttpStatusCode Status = HttpStatusCode.OK;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Uris.Add(request.RequestUri!);
        HasAuth |= request.Headers.Authorization != null;
        if (Error != null) throw Error;
        Request = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Path = request.RequestUri!.AbsolutePath;
        return new HttpResponseMessage(Status) { Content = new StringContent(Body) };
    }
}
