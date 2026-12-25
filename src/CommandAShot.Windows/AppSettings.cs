namespace CommandAShot.Windows;

public sealed class AppSettings
{
	public string Hotkey { get; set; } = "Ctrl+Shift+A";


	public string? OcrLanguageTag { get; set; }

	public string TargetLanguage { get; set; } = "zh";

	public bool SmartTranslation { get; set; } = true;

	public string TranslationProvider { get; set; } = "local";

	[System.Text.Json.Serialization.JsonIgnore]
	public string EffectiveProvider => TranslationProvider switch
	{
		"mymemory" or "deepseek" or "openrouter" => TranslationProvider,
		// Old "auto" settings must stay offline even if Chrome removes its language pack.
		_ => "local"
	};

	public bool MyMemoryConsent { get; set; }

	public bool FreeTranslationConsent { get; set; }


	public string OcrProvider { get; set; } = "local";


	public string OpenRouterModel { get; set; } = "google/gemini-2.5-flash";


	public bool OpenRouterConsent { get; set; }

	public bool DeepSeekConsent { get; set; }

	public int ColorIndex { get; set; }

	public float BrushWidth { get; set; } = 4f;


	public AppSettings Clone()
	{
		return (AppSettings)MemberwiseClone();
	}
}
