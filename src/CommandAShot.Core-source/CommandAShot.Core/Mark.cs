using System.Collections.Generic;
using System.Drawing;

namespace CommandAShot.Core;

public sealed class Mark
{
	public DrawingTool Tool { get; set; }

	public List<PointF> Points { get; set; } = new List<PointF>();


	public Color Color { get; set; } = Color.Red;


	public float Width { get; set; } = 4f;

	public string Text { get; set; } = string.Empty;

	public float TextSize { get; set; } = 22f;

	public float TextWidth { get; set; }

	public Mark Clone()
	{
		return new Mark
		{
			Tool = Tool,
			Points = new List<PointF>(Points),
			Color = Color,
			Width = Width,
			Text = Text,
			TextSize = TextSize,
			TextWidth = TextWidth
		};
	}
}
