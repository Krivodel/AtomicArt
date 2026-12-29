using System.Collections.Immutable;

namespace AtomicArt.Desktop.Services.Generation.Editing;

internal sealed class ReferenceEditHistory(ImmutableList<ReferenceEditStroke> initial)
{
    public ImmutableList<ReferenceEditStroke> Strokes { get; private set; } = initial;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    private readonly Stack<ImmutableList<ReferenceEditStroke>> _undo = new();
    private readonly Stack<ImmutableList<ReferenceEditStroke>> _redo = new();

    public void Add(ReferenceEditStroke stroke)
    {
        ArgumentNullException.ThrowIfNull(stroke);

        Replace(Strokes.Add(stroke));
    }

    public void Clear()
    {
        Replace(ImmutableList<ReferenceEditStroke>.Empty);
    }

    public void Undo()
    {
        if (_undo.TryPop(out ImmutableList<ReferenceEditStroke>? previous))
        {
            _redo.Push(Strokes);
            Strokes = previous;
        }
    }

    public void Redo()
    {
        if (_redo.TryPop(out ImmutableList<ReferenceEditStroke>? next))
        {
            _undo.Push(Strokes);
            Strokes = next;
        }
    }

    private void Replace(ImmutableList<ReferenceEditStroke> strokes)
    {
        _undo.Push(Strokes);
        _redo.Clear();
        Strokes = strokes;
    }
}
