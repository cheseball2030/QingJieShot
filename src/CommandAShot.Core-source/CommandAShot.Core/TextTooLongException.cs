using System;

namespace CommandAShot.Core;

public sealed class TextTooLongException : Exception
{
	public int Limit { get; }

	public int Actual { get; }

	public TextTooLongException(int limit, int actual)
		: base($"Text is too long ({actual} > {limit} characters).")
	{
		Limit = limit;
		Actual = actual;
	}
}
