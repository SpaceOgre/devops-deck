namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// The words of a commit and the room it takes from the middle of its dot. In a graph to the right its tags are above it and its
/// name below, in one that goes down or up both are to the right of it.
/// </summary>
internal sealed class GitSizes
{
    /// <summary>How far a dot reaches from its middle.</summary>
    public const int Dot = 10;

    /// <summary>Between a dot and words, and between words.</summary>
    public const int Room = 5;
    public const double Letters = 12;
    public const int LineHeight = 16;

    /// <summary>In front of a tag's words, where its point and its hole are, and after them.</summary>
    public const int TagPoint = 16;
    private const int TagEnd = 7;
    private const int Most = 150;

    public GitSizes(GitCommit commit, bool isUpright)
    {
        Name = commit.Name is { } name ? Break(name, isName: false) : null;
        Tags = [.. commit.Tags.Select(t => Break(t, isName: false))];
        TagsWidth = Tags.Select(t => t.Width + TagPoint + TagEnd).DefaultIfEmpty(0).Max();
        TagsHeight = Tags.Sum(t => HeightOf(t) + Room) - (Tags.Count > 0 ? Room : 0);
        var (nameWidth, nameHeight) = (Name?.Width ?? 0, HeightOf(Name));
        if (isUpright)
        {
            (Along, Before) = (Math.Max(Dot, Math.Max(nameHeight, TagsHeight) / 2d), Dot);
            After = Dot + (Name is null ? 0 : Room + nameWidth) + (Tags.Count == 0 ? 0 : Room + TagsWidth);
        }
        else
        {
            Along = Math.Max(Dot, Math.Max(nameWidth, TagsWidth) / 2);
            (Before, After) = (Dot + (Tags.Count == 0 ? 0 : Room + TagsHeight), Dot + (Name is null ? 0 : Room + nameHeight));
        }
    }

    public BrokenWords? Name { get; }

    public IReadOnlyList<BrokenWords> Tags { get; }

    /// <summary>All tags are as wide as the widest.</summary>
    public double TagsWidth { get; }

    public int TagsHeight { get; }

    /// <summary>Along its lane, to either side.</summary>
    public double Along { get; }

    /// <summary>Across its lane, to the side of the lane before.</summary>
    public double Before { get; }

    /// <summary>Across its lane, to the side of the next one.</summary>
    public double After { get; }

    public static BrokenWords Break(string words, bool isName) => BrokenWords.Of(words, isName ? Most + 30 : Most, Letters, isBold: isName);

    /// <summary>The size of a tag, and of nothing.</summary>
    public static int HeightOf(BrokenWords? words) => words is null ? 0 : (words.Lines.Count * LineHeight) + 4;

    /// <summary>The size of the frame around a branch's name.</summary>
    public static (double Width, double Height) NameOf(BrokenWords name) => (name.Width + 18, (name.Lines.Count * LineHeight) + 8);
}
