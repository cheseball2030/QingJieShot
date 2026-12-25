namespace CommandAShot.Core;

public enum OpenRouterOcrErrorKind
{
	NoKey,
	Auth,
	Credits,
	RateLimit,
	Server,
	Network,
	Empty,
	Unknown
}
