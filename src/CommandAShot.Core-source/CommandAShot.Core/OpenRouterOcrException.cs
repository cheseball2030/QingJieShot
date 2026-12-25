using System;
using System.Net;

namespace CommandAShot.Core;

public sealed class OpenRouterOcrException : Exception
{
	public OpenRouterOcrErrorKind Kind { get; }

	public HttpStatusCode? Status { get; }

	public OpenRouterOcrException(OpenRouterOcrErrorKind kind, string message, HttpStatusCode? status = null, Exception? inner = null)
		: base(message, inner)
	{
		Kind = kind;
		Status = status;
	}
}
