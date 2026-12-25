using System;

namespace CommandAShot.Windows;

public sealed class OcrUnavailableException : Exception
{
	public OcrUnavailableException(string message)
		: base(message)
	{
	}
}
