using System.Diagnostics;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A block of a sequence and what stands in it.</summary>
internal sealed class SequenceFrame(string type)
{
    private readonly List<SequenceStep> _steps = [];
    private readonly List<SequenceFrame> _frames = [];
    private readonly List<string> _headings = [];

    /// <summary>"loop", "alt" and so on, or "rect".</summary>
    public string Type { get; } = type;

    /// <summary>The leftmost of those it is around.</summary>
    public int First { get; private set; } = int.MaxValue;

    /// <summary>The rightmost.</summary>
    public int Last { get; private set; } = -1;

    /// <summary>What is said at its head and at the head of each other part.</summary>
    public IReadOnlyList<string> Headings => _headings;

    /// <summary>The messages and notes right in it.</summary>
    public IReadOnlyList<SequenceStep> Steps => _steps;

    /// <summary>The blocks right in it.</summary>
    public IReadOnlyList<SequenceFrame> Frames => _frames;

    /// <summary>All blocks by the step they start with, an inner one before the one around it.</summary>
    public static Dictionary<int, SequenceFrame> In(IReadOnlyList<SequenceStep> steps)
    {
        var frames = new Dictionary<int, SequenceFrame>();
        var open = new Stack<(int Start, SequenceFrame Frame)>();
        foreach (var (i, step) in steps.Index())
        {
            switch (step)
            {
                case SequenceStep.Open start:
                    open.Push((i, new(start.Type)));
                    if (start.Type != "rect")
                    {
                        open.Peek().Frame._headings.Add(start.Words);
                    }

                    break;
                case SequenceStep.Part part:
                    open.Peek().Frame._headings.Add(part.Words);
                    break;
                case SequenceStep.Close:
                    var (at, ended) = open.Pop();
                    frames.Add(at, ended);
                    if (!open.TryPeek(out var around))
                    {
                        ended.Settle(0);
                    }
                    else
                    {
                        around.Frame._frames.Add(ended);
                        around.Frame.Include(ended.First, ended.Last);
                    }

                    break;
                case SequenceStep.Message message:
                    Add(message, Math.Min(message.From, message.To), Math.Max(message.From, message.To));
                    break;
                case SequenceStep.Note note:
                    Add(note, note.First, note.Last);
                    break;
                case SequenceStep.Turn:
                    // Its bar goes with the messages.
                    break;
                default:
                    throw new UnreachableException();
            }
        }

        return frames;

        void Add(SequenceStep step, int first, int last)
        {
            if (open.TryPeek(out var frame))
            {
                frame.Frame._steps.Add(step);
                frame.Frame.Include(first, last);
            }
        }
    }

    // One with nothing in it stands at the first line of the one around it.
    private void Settle(int first)
    {
        if (Last < 0)
        {
            Include(first, first);
        }

        _frames.ForEach(f => f.Settle(First));
    }

    private void Include(int first, int last) => (First, Last) = (Math.Min(First, first), Math.Max(Last, last));
}
