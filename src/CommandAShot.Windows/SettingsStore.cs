using System;
using System.IO;
using System.Text.Json;

namespace CommandAShot.Windows;

public sealed class SettingsStore
{
	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	public string RootDirectory { get; }

	public string FilePath { get; }

	public SettingsStore()
	{
		RootDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CommandAShot");
		FilePath = Path.Combine(RootDirectory, "settings.json");
	}

	public AppSettings Load()
	{
		try
		{
			if (!File.Exists(FilePath))
			{
				return new AppSettings();
			}
			return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) ? 1 : 0) != 0)
		{
			return new AppSettings();
		}
	}

	public void Save(AppSettings settings)
	{
		Directory.CreateDirectory(RootDirectory);
		string text = FilePath + ".tmp";
		File.WriteAllText(text, JsonSerializer.Serialize(settings, JsonOptions));
		File.Move(text, FilePath, overwrite: true);
	}
}
