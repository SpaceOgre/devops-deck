using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Tests.Shared.Profiles;

/// <summary>
/// The merge queue's texts written without regular expressions: what is written says precisely what was typed, and an
/// expression is shown as a text only when writing it back finds the same matches in the same places.
/// </summary>
public class MergeQueueTextTests
{
    private static readonly string[] _parts = ["place", "suffix", "priority", "activity"];

    [Test]
    [Arguments("Car {place}{priority: express}: {activity}", @"^Car (?<place>\d+)(?<priority> express)?: (?<activity>.+)$")]
    [Arguments("On the platform, {activity}", "^On the platform, (?<activity>.+)$")]
    [Arguments("No ticket{anything}", "^No ticket")]
    [Arguments("{anything}delayed", "delayed$")]
    [Arguments("{anything}delayed{anything}", "delayed")]
    [Arguments("{anything}", ".*")]
    [Arguments("{place}{suffix} in line", @"^(?<place>\d+)(?<suffix>st|nd|rd|th) in line$")]
    [Arguments("{priority:express }Car {place}", @"^(?<priority>express )?Car (?<place>\d+)$")]
    [Arguments("Left {anything} at {activity}{anything}", "^Left .* at (?<activity>.+)")]
    [Arguments(@"Is it 100% (1.5 + 2) $5 [a|b]* \ ^?", @"^Is it 100% \(1\.5 \+ 2\) \$5 \[a\|b]\* \\ \^\?$")]
    [Arguments("{{place} is {place}", @"^\{place} is (?<place>\d+)$")]
    [Arguments("  Två   spår – 🚆 # ", "^  Två   spår – 🚆 # $")]
    [Arguments("", "")]
    public async Task A_text_is_written_as_an_expression_and_read_back(string text, string expression)
    {
        await Assert.That(MergeQueueText.Parse(text).ToExpression()).IsEqualTo(expression);
        await Assert.That(MergeQueueText.FromExpression(expression)?.ToString()).IsEqualTo(text);
    }

    /// <summary>Every sequence of up to four pieces, of each kind and of words that are hard to write.</summary>
    [Test]
    public async Task Every_text_comes_back_from_its_expression()
    {
        MergeQueuePiece[] pieces =
        [
            new(MergeQueuePieceKind.Place), new(MergeQueuePieceKind.Suffix), new(MergeQueuePieceKind.Activity), new(MergeQueuePieceKind.Anything),
            new(MergeQueuePieceKind.Priority, " express"), new(MergeQueuePieceKind.Priority, "(a|b)$ "),
            new(MergeQueuePieceKind.Words, "Car "), new(MergeQueuePieceKind.Words, "^"), new(MergeQueuePieceKind.Words, @"a\"), new(MergeQueuePieceKind.Words, "$"),
            new(MergeQueuePieceKind.Words, "{"), new(MergeQueuePieceKind.Words, "}"), new(MergeQueuePieceKind.Words, ".*"), new(MergeQueuePieceKind.Words, ")?"),
        ];
        var texts = new List<string> { string.Empty };
        var all = new List<string>();
        for (var length = 1; length <= 4; length++)
        {
            texts = [.. texts.SelectMany(t => pieces.Select(p => t + MergeQueueText.PartText(p.Kind, p.Text)))];
            all.AddRange(texts);
        }

        var wrong = new List<string>();
        foreach (var text in all)
        {
            // Anything twice in a row is anything.
            var typed = MergeQueueText.Parse(text);
            var once = typed.ToString();
            var back = MergeQueueText.FromExpression(typed.ToExpression());
            if (back is null || back.ToString() != once || !back.Pieces.SequenceEqual(typed.Pieces)
                || back.ToExpression() != typed.ToExpression() || (!text.Contains("{anything}{anything}", StringComparison.Ordinal) && once != text))
            {
                wrong.Add($"{text} → {typed.ToExpression()} → {back}");
            }
        }

        await Assert.That(wrong.Take(10)).IsEmpty();
        await Assert.That(all).Count().IsEqualTo(14 + (14 * 14) + (14 * 14 * 14) + (14 * 14 * 14 * 14));
    }

    [Test]
    [Arguments("(?i)^car")]
    [Arguments("^Car|^Train")]
    [Arguments("^No ticket.*$")]
    [Arguments("^.*delayed")]
    [Arguments(".*delayed")]
    [Arguments("^a.*.*b$")]
    [Arguments("^a.*?b$")]
    [Arguments(@"^Car (?<place>\d+)?$")]
    [Arguments(@"^Car (?<place>\d{1,3})$")]
    [Arguments("^Car (?<place>[0-9]+)$")]
    [Arguments(@"^Car (?<place>\d+)(?<priority> express|vip)?$")]
    [Arguments("^Car(?<priority> express)$")]
    [Arguments("^Car(?<priority>)?$")]
    [Arguments("^Car(?<priority> express)?*$")]
    [Arguments("^(?<activity>.*)$")]
    [Arguments("^(?<activity>.+?)$")]
    [Arguments("^(?<other>.+)$")]
    [Arguments("^(Car)$")]
    [Arguments("^(?<suffix>st|nd)$")]
    [Arguments(@"^\w+$")]
    [Arguments(@"^\bCar\z")]
    [Arguments(@"^Car\")]
    [Arguments(@"^(?<place>\d+)\<place>$")]
    [Arguments("^Cars?$")]
    [Arguments("^a+$")]
    [Arguments("^a{2}$")]
    [Arguments("^a$b")]
    [Arguments("^^a$")]
    [Arguments("^a$$")]
    [Arguments("a^b")]
    [Arguments("^[Cc]ar$")]
    [Arguments("^a.b$")]
    [Arguments("^")]
    [Arguments("$")]
    [Arguments("^$")]
    [Arguments("^a\nb$")]
    public async Task An_expression_that_says_more_is_not_shown_as_a_text(string expression) =>
        await Assert.That(MergeQueueText.FromExpression(expression)?.ToString()).IsNull();

    [Test]
    [Arguments(@"^Car\ \-\ (?<place>\d+)$", "Car - {place}")]
    [Arguments("^No ticket.*", "No ticket{anything}")]
    [Arguments("^a]b}$", "a]b}")]
    [Arguments(@"a\$", "{anything}a${anything}")]
    [Arguments(@"a\\$", @"{anything}a\")]
    public async Task Another_spelling_of_the_same_is_shown_as_a_text(string expression, string text)
    {
        await Assert.That(MergeQueueText.FromExpression(expression)?.ToString()).IsEqualTo(text);
        await Assert.That(Differences(expression, MergeQueueText.Parse(text).ToExpression(), Samples())).IsEmpty();
    }

    /// <summary>
    /// Expressions put together from pieces of any kind, also those a text cannot say: each one shown as a text is written
    /// back as one that finds the same in every sample, part for part.
    /// </summary>
    [Test]
    public async Task What_is_shown_as_a_text_finds_the_same_when_written_back()
    {
        string[] pieces =
        [
            "Car ", "a", @"\.", @"\-", " ", "]", "}", ".*", ".", "?", "$", "^", "|", ")", "(", @"\d", @"(?<place>\d+)", "(?<suffix>st|nd|rd|th)",
            "(?<priority> express)?", "(?<priority> express)", "(?<activity>.+)", "(?<activity>.+)?",
        ];
        var samples = Samples();
        var random = new Random(20261224);
        var shown = 0;
        var wrong = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 30_000; i++)
        {
            var body = string.Concat(Enumerable.Range(0, random.Next(1, 5)).Select(_ => pieces[random.Next(pieces.Length)]));
            var expression = (random.Next(3) > 0 ? "^" : string.Empty) + body + (random.Next(3) > 0 ? "$" : string.Empty);
            if (!seen.Add(expression) || MergeQueueText.FromExpression(expression) is not { } text)
            {
                continue;
            }

            shown++;
            if (text.ToExpression() is var written && written != expression)
            {
                wrong.AddRange(Differences(expression, written, samples).Take(1));
            }
        }

        await Assert.That(wrong.Take(10)).IsEmpty();
        await Assert.That(shown).IsGreaterThan(1000);
    }

    [Test]
    [Arguments("Car {place", "{place")]
    [Arguments("Car {number}", "{number}")]
    [Arguments("Car {priority}", "{priority}")]
    [Arguments("Car {priority: }", "{priority: }")]
    [Arguments("Car {{number}", null)]
    [Arguments("Car { Place }", null)]
    public async Task A_brace_that_starts_no_part_is_text_and_is_named(string text, string? unknown)
    {
        var parsed = MergeQueueText.Parse(text);
        await Assert.That(parsed.Unknown).IsEqualTo(unknown);
        await Assert.That(MergeQueueText.FromExpression(parsed.ToExpression())!.Pieces).IsEquivalentTo(parsed.Pieces);
    }

    [Test]
    public async Task The_parts_are_where_they_were_typed()
    {
        var text = "Car {place}{priority: express}: {activity}";
        await Assert.That(MergeQueueText.Parse(text).Parts.Select(p => text.Substring(p.Start, p.Length)))
            .IsEquivalentTo(["{place}", "{priority: express}", "{activity}"]);
    }

    private static List<string> Samples()
    {
        string[] pieces = ["Car ", "a", ".", "-", " ", "]", "}", "$", "^", "?", "1", "22", "st", "th", " express", "\n", "\\", "x"];
        var random = new Random(1224);
        return
        [
            string.Empty, "Car 1 express: departing", "a\n", "a\nb", "No ticket", "No ticket\nat all",
            .. Enumerable.Range(0, 300).Select(_ => string.Concat(Enumerable.Range(0, random.Next(1, 8)).Select(_ => pieces[random.Next(pieces.Length)]))),
        ];
    }

    private static IEnumerable<string> Differences(string first, string second, IEnumerable<string> samples)
    {
        var (one, two) = (WithoutLimit(MergeQueueExpression.Read(first, out var firstError)), WithoutLimit(MergeQueueExpression.Read(second, out var secondError)));
        if (one is null || two is null)
        {
            yield return $"{first} ({firstError}) or {second} ({secondError}) cannot be read";
            yield break;
        }

        foreach (var sample in samples)
        {
            if (Found(one, sample) is var a && Found(two, sample) is var b && a != b)
            {
                yield return $"{first} and {second} differ on \"{sample}\": {a}, {b}";
            }
        }
    }

    // What the app uses of a match: whether there is one, and its named parts.
    // The app's time limit counts one that ran out as no match, which a busy machine does in one of thousands.
    private static Regex? WithoutLimit(Regex? expression) => expression is null ? null : new Regex(expression.ToString(), expression.Options);

    private static string Found(Regex expression, string sample) => MergeQueueExpression.Match(expression, sample) is not { } match
        ? "no match"
        : string.Join('|', _parts.Select(p => match.Groups[p] is { Success: true } group ? $"{group.Index}:{group.Value}" : "-"));
}
