namespace CommandAShot.Core;

public sealed record TranslationTarget(string Id, string DisplayName, string PromptName)
{
	public override string ToString()
	{
		return DisplayName;
	}
}
