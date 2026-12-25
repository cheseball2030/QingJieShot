using System.Collections.Generic;
using System.Drawing;

namespace CommandAShot.Core;

public readonly record struct EditSnapshot(RectangleF Selection, IReadOnlyList<Mark> Marks);
