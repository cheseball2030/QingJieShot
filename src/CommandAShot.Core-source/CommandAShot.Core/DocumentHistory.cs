using System.Collections.Generic;
using System.Linq;

namespace CommandAShot.Core;

public sealed class DocumentHistory
{
	private readonly Stack<EditSnapshot> _undo = new Stack<EditSnapshot>();

	private readonly Stack<EditSnapshot> _redo = new Stack<EditSnapshot>();

	private const int MaxDepth = 60;

	public bool CanUndo => _undo.Count > 0;

	public bool CanRedo => _redo.Count > 0;

	public void Push(EditSnapshot before)
	{
		_undo.Push(before);
		if (_undo.Count > MaxDepth)
		{
			// Stack enumeration starts at the newest edit. Push the retained edits oldest first.
			EditSnapshot[] array = _undo.Take(MaxDepth).Reverse().ToArray();
			_undo.Clear();
			foreach (EditSnapshot item in array)
			{
				_undo.Push(item);
			}
		}
		_redo.Clear();
	}

	public EditSnapshot? Undo(EditSnapshot current)
	{
		if (_undo.Count == 0)
		{
			return null;
		}
		EditSnapshot value = _undo.Pop();
		_redo.Push(current);
		return value;
	}

	public EditSnapshot? Redo(EditSnapshot current)
	{
		if (_redo.Count == 0)
		{
			return null;
		}
		EditSnapshot value = _redo.Pop();
		_undo.Push(current);
		return value;
	}

	public void Clear()
	{
		_undo.Clear();
		_redo.Clear();
	}
}
