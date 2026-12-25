using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace CommandAShot.Core;

public sealed class ScreenshotDocument
{
	public SizeF ImageSize { get; }

	public SizeF PointSize { get; }

	public RectangleF Selection { get; set; }

	public List<Mark> Marks { get; } = new List<Mark>();


	public Rectangle PixelRect => SelectionGeometry.PixelRect(Selection, PointSize, ImageSize);

	public RectangleF SnappedSelection => SelectionGeometry.SnappedSelection(PixelRect, PointSize, ImageSize);

	public ScreenshotDocument(SizeF imageSize, SizeF pointSize)
	{
		if (!SelectionGeometry.IsFinite(imageSize) || imageSize.Width <= 0f || imageSize.Height <= 0f)
		{
			throw new ArgumentOutOfRangeException("imageSize");
		}
		if (!SelectionGeometry.IsFinite(pointSize) || pointSize.Width <= 0f || pointSize.Height <= 0f)
		{
			throw new ArgumentOutOfRangeException("pointSize");
		}
		ImageSize = imageSize;
		PointSize = pointSize;
	}

	public EditSnapshot Snapshot()
	{
		return new EditSnapshot(Selection, Marks.Select((Mark m) => m.Clone()).ToArray());
	}

	public void Restore(EditSnapshot snapshot)
	{
		Selection = snapshot.Selection;
		Marks.Clear();
		Marks.AddRange(snapshot.Marks.Select((Mark m) => m.Clone()));
	}

	public void MoveSelection(SizeF delta, RectangleF bounds)
	{
		Selection = SelectionGeometry.Move(Selection, delta, bounds);
	}

	public void ClampSelection(RectangleF bounds)
	{
		Selection = SelectionGeometry.Normalize(new PointF(Math.Clamp(Selection.Left, bounds.Left, bounds.Right), Math.Clamp(Selection.Top, bounds.Top, bounds.Bottom)), new PointF(Math.Clamp(Selection.Right, bounds.Left, bounds.Right), Math.Clamp(Selection.Bottom, bounds.Top, bounds.Bottom)), bounds);
	}
}
