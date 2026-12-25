namespace CommandAShot.Core;

public enum DeepSeekErrorKind
{
	NoKey,
	Auth,
	Payment,
	RateLimit,
	Timeout,
	Network,
	Api,
	Empty
}
