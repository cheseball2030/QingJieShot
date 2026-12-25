using System.Collections.Generic;
using System.Drawing;

namespace CommandAShot.Windows;

public sealed record OcrTextBlock(string Id, string Text, RectangleF Bounds, IReadOnlyList<OcrWordBox> Words);
