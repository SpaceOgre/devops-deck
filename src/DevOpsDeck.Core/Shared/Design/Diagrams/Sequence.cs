namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>What a sequence diagram's text says, in its order: what <see cref="SequenceLayout"/> places.</summary>
internal sealed record Sequence(IReadOnlyList<SequenceActor> Actors, IReadOnlyList<SequenceBox> Boxes, IReadOnlyList<SequenceStep> Steps);

/// <summary>Who takes part. Others name it by its place in <see cref="Sequence.Actors"/>, which is its place from the left.</summary>
/// <param name="IsCreated">Whether it comes in with a message (<see cref="SequenceStep.Message.Creates"/>) and is not there from the start.</param>
internal sealed record SequenceActor(string Id, string Words, bool IsPerson, bool IsCreated);

/// <summary>A box around some who stand beside each other.</summary>
internal sealed record SequenceBox(int First, int Last, string Words);

/// <summary>What the end of a message looks like.</summary>
internal enum SequenceHead
{
    None,
    Arrow,
    Open,
    Cross,
}

internal enum SequenceSide
{
    Left,
    Right,
    Over,
}

/// <summary>One thing after the other, from the top.</summary>
internal closed record SequenceStep
{
    /// <param name="IsBoth">Whether its start has an arrow's head too.</param>
    /// <param name="Creates">Whether whom it reaches comes in with it.</param>
    /// <param name="Destroys">Who is gone after it, or null.</param>
    public sealed record Message(int From, int To, bool IsDashed, SequenceHead Head, bool IsBoth, int? Number, string Words, bool Creates, int? Destroys) : SequenceStep;

    /// <param name="First">The leftmost it is about.</param>
    /// <param name="Last">The rightmost, often the same.</param>
    /// <param name="About">Both by their names, in the order of the text.</param>
    public sealed record Note(SequenceSide Side, int First, int Last, string About, string Words) : SequenceStep;

    /// <summary>A block starts: "loop", "alt" and so on, or "rect", which is a colour behind what it holds.</summary>
    public sealed record Open(string Type, string Words) : SequenceStep;

    /// <summary>The next part of a block: "else", "and", "option".</summary>
    public sealed record Part(string Words) : SequenceStep;

    public sealed record Close : SequenceStep;

    /// <summary>Someone starts or stops being at work.</summary>
    public sealed record Turn(int Actor, bool IsStart) : SequenceStep;
}
