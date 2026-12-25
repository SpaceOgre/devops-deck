using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>The people chosen in the long texts of the Edit form, as one, and which text the suggestions are for.</summary>
/// <param name="texts">The form's long texts.</param>
internal sealed class EditMentions(IReadOnlyList<EditedText> texts)
{
    private EditedText? _written;

    /// <summary>The text whose list is open, else the one <see cref="Write"/> wrote last, else the first that can be typed in.</summary>
    public MentionSession? Typing =>
        (texts.FirstOrDefault(t => t.Mentions.Session.Suggestions.IsShown) ?? _written ?? texts.FirstOrDefault(t => t.CanType))?.Mentions.Session;

    /// <summary>Everyone chosen, by id: what is kept beside the texts.</summary>
    public IReadOnlyDictionary<Guid, string> Chosen =>
        texts.SelectMany(t => t.Mentions.Chosen ?? new Dictionary<Guid, string>()).DistinctBy(p => p.Key).ToDictionary();

    /// <summary>The lines of someone else's change with names in place of ids, as in the review, also for a text the form lacks.</summary>
    public IReadOnlyList<ChangedLine> InNames(OtherChange change)
    {
        if ((texts.FirstOrDefault(t => t.Field == change.Field) ?? (texts.Count > 0 ? texts[0] : null)) is not { } text)
        {
            return change.Lines;
        }

        var inNames = text.Mentions.InNames(change.Texts.Before, change.Texts.After);
        return [.. change.Lines.Select(l => l with { Text = inNames(l.Text) })];
    }

    /// <summary>Completes when nothing that is suggested is being read.</summary>
    public Task WhenLoadedAsync() => Task.WhenAll(texts.Select(t => t.Mentions.Session.Suggestions.WhenLoadedAsync()));

    /// <summary>For <c>--action</c>: <paramref name="value"/> as the text of <paramref name="field"/>, where <c>\n</c> starts a line; false when it cannot be typed in.</summary>
    public bool Write(string field, string value)
    {
        if (texts.FirstOrDefault(t => t.Field == field && t.CanType) is not { } text)
        {
            return false;
        }

        _written = text;
        text.Text = value.Replace("\\n", "\n", StringComparison.Ordinal);
        return true;
    }
}
