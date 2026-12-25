using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A pie chart. Of two slices with one name Mermaid shows the first, so there is none.</summary>
internal sealed class SaidSlices : DiagramSaid
{
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);

    public override bool Takes(Match statement)
    {
        TakeHeader(statement);
        if (Words(statement, "t") is not { } words)
        {
            return true;
        }

        Facts.Add("pie-slice", $"{_names.Count + 1}", words, DiagramFacts.Number(statement.Groups["value"].Value));
        Facts.AddWords(words);
        return _names.Add(words);
    }
}

/// <summary>A user journey: its tasks with their score and who takes part.</summary>
internal sealed class SaidJourney : DiagramSaid
{
    private readonly List<(string Words, int Section)> _tasks = [];
    private readonly HashSet<string> _people = new(StringComparer.Ordinal);
    private int _section = -1;
    private int _count;

    public override void End()
    {
        base.End();
        foreach (var (words, section) in _tasks)
        {
            Places.Add("in", words, $"{section}");
        }
    }

    public override bool Takes(Match statement)
    {
        TakeHeader(statement);
        if (Words(statement, "section") is { } section)
        {
            _section++;
            Facts.AddWords(section);
            Places.Add("group", $"{_section}", null);
            Places.Add("heading", $"{_section}", section);
        }
        else if (Words(statement, "t") is { } words)
        {
            if (_section < 0)
            {
                Places.Add("group", $"{++_section}", null);
            }

            _tasks.Add((words, _section));
            Facts.Add("journey-task", $"{++_count}", statement.Groups["score"].Value, $"{_section}", words);
            foreach (Capture who in statement.Groups["who"].Captures)
            {
                Facts.Add("actor-dot", DiagramText.Said(who.Value));
                _people.Add(DiagramText.Said(who.Value));
            }
        }

        // There are eight colours to tell them apart.
        return _people.Count <= 8;
    }
}

/// <summary>A timeline: its periods with their events.</summary>
internal sealed class SaidPeriods : DiagramSaid
{
    private readonly List<(string Words, string? Section)> _placed = [];
    private string? _section;
    private int _period;
    private int _event;

    public override void End()
    {
        base.End();
        foreach (var (words, section) in _placed.Where(_ => _section is not null))
        {
            Places.Add("in", words, section);
        }
    }

    public override bool Takes(Match statement)
    {
        TakeHeader(statement);
        if (Words(statement, "section") is { } section)
        {
            Facts.AddWords(section);
            Places.Add("group", section, null);
            Places.Add("heading", section, section);
            _section = section;
        }

        if (Words(statement, "t") is { } words)
        {
            Facts.Add("timeline-period", $"{++_period}", words);
            _placed.Add((words, _section));
            _event = 0;
        }

        foreach (Capture said in statement.Groups["event"].Captures)
        {
            Facts.Add("timeline-event", $"{_period}", $"{++_event}", DiagramText.Said(said.Value));
            _placed.Add((DiagramText.Said(said.Value), _section));
        }

        return true;
    }
}
