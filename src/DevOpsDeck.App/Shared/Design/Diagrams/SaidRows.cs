using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>A pie chart. Of two slices with one name Mermaid shows the first, so there is none.</summary>
internal sealed class SaidSlices : DiagramSaid
{
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);

    public override bool Takes(Match statement)
    {
        TakeTitle(statement);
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
    private int _section = -1;
    private int _count;

    public override bool Takes(Match statement)
    {
        TakeTitle(statement);
        if (Words(statement, "section") is { } section)
        {
            _section++;
            Facts.AddWords(section);
        }
        else if (Words(statement, "t") is { } words)
        {
            _section = Math.Max(_section, 0);
            Facts.Add("journey-task", $"{++_count}", statement.Groups["score"].Value, $"{_section}", words);
            foreach (Capture who in statement.Groups["who"].Captures)
            {
                Facts.Add("actor-dot", DiagramText.Said(who.Value));
            }
        }

        return true;
    }
}

/// <summary>A timeline: its periods with their events.</summary>
internal sealed class SaidPeriods : DiagramSaid
{
    private int _period;
    private int _event;

    public override bool Takes(Match statement)
    {
        TakeTitle(statement);
        if (Words(statement, "section") is { } section)
        {
            Facts.AddWords(section);
        }

        if (Words(statement, "t") is { } words)
        {
            Facts.Add("timeline-period", $"{++_period}", words);
            _event = 0;
        }

        foreach (Capture said in statement.Groups["event"].Captures)
        {
            Facts.Add("timeline-event", $"{_period}", $"{++_event}", DiagramText.Said(said.Value));
        }

        return true;
    }
}
