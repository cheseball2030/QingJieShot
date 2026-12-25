using System.Drawing;

namespace CommandAShot.Windows;

public sealed record OcrWordBox(string Text, RectangleF Bounds);
