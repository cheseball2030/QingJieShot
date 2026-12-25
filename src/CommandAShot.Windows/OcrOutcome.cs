using System.Collections.Generic;

namespace CommandAShot.Windows;

public sealed record OcrOutcome(string Text, string LanguageTag, long ElapsedMs, IReadOnlyList<OcrTextBlock> Blocks);
