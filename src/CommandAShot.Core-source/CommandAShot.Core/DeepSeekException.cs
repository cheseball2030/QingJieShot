using System;

namespace CommandAShot.Core;

public sealed class DeepSeekException : Exception
{
	public DeepSeekErrorKind Kind { get; }

	public DeepSeekException(DeepSeekErrorKind kind, string message, Exception? inner = null)
		: base(message, inner)
	{
		Kind = kind;
	}
}
