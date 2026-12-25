using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>A Gantt chart's tags beside each other, the days of its axis as the text asks, and milestones near its end.</summary>
public sealed class GanttChartTests
{
    private const string Sprints = """
        gantt
            title Sprints
            dateFormat  YYYY-MM-DD
            axisFormat  Week %W

            section Sprint 1
            Coding        :s1code,   2026-05-04, 14d
            Testing (only fixes) :crit, s1test, 2026-05-18, 7d
            Freeze 2.0.0 :milestone, done, 2026-05-18, 0d
            To production :milestone, crit, 2026-05-25, 0d
        """;

    [Test]
    public async Task A_chart_with_two_words_on_a_task_and_weeks_on_its_axis_is_drawn()
    {
        var drawn = await Diagrams.DrawAsync(Sprints);

        await Assert.That(drawn.WhyNot).IsNull();
        await Assert.That(drawn.Picture!.Lacks).IsEqualTo("The line for today is not drawn.");
        await Assert.That(Diagrams.Words(drawn).Where(w => w.StartsWith("Week ", StringComparison.Ordinal)).Distinct()).IsEquivalentTo(["Week 18", "Week 19", "Week 20", "Week 21"]);
        await Assert.That(Diagrams.Words(drawn)).Contains("Done").And.Contains("Critical").And.Contains("Planned");
    }

    [Test]
    [Arguments("crit, done", "Done")]
    [Arguments("done, crit", "Done")]
    [Arguments("crit, active", "Active")]
    [Arguments("milestone, crit, done", "Done")]
    public async Task A_critical_task_that_is_done_or_under_way_says_both(string tags, string word)
    {
        var drawn = await Diagrams.DrawAsync($"gantt\nOne :{tags}, 2026-01-05, {(tags.StartsWith('m') ? "0d" : "5d")}\nTwo :2026-01-05, 9d");

        await Assert.That(drawn.WhyNot).IsNull();
        await Assert.That(Diagrams.Words(drawn)).Contains(word).And.Contains("Critical");
    }

    [Test]
    [Arguments("%Y-%m-%d", "2026-01-05")]
    [Arguments("%d/%m/%y", "05/01/26")]
    [Arguments("%e %b", " 5 Jan")]
    [Arguments("%e %B", " 5 January")]
    [Arguments("%a %A", "Mon Monday")]
    [Arguments("day %j", "day 005")]
    [Arguments("W%W U%U V%V", "W01 U01 V02")]
    public async Task A_day_is_written_as_the_axis_format_asks(string format, string words)
    {
        await Assert.That(GanttAxis.Written(new(2026, 1, 5), format)).IsEqualTo(words);
    }

    /// <summary>2027 begins on a Friday: the days before its first Monday and Sunday are in week 0, and in ISO week 53.</summary>
    [Test]
    public async Task The_first_days_of_a_year_are_in_week_0()
    {
        await Assert.That(GanttAxis.Written(new(2027, 1, 1), "%W %U %V")).IsEqualTo("00 00 53");
        await Assert.That(GanttAxis.Written(new(2027, 1, 3), "%W %U %V")).IsEqualTo("00 01 53");
        await Assert.That(GanttAxis.Written(new(2027, 1, 4), "%W %U %V")).IsEqualTo("01 01 01");
    }

    [Test]
    [Arguments("2026-01-05, 3d")]
    [Arguments("2026-01-05, 40d")]
    [Arguments("2026-01-05, 900d")]
    public async Task Long_words_of_the_axis_are_left_out_before_they_lie_on_each_other(string task)
    {
        var drawn = await Diagrams.DrawAsync($"gantt\naxisFormat %A %e %B %Y\nOne :{task}");

        await Assert.That(drawn.WhyNot).IsNull();
        var marks = drawn.Picture!.Shapes.OfType<DiagramWords>().Where(w => w.Text.Contains("day", StringComparison.Ordinal))
            .Select(w => DiagramPlaces.BoundsOf(w)).OrderBy(b => b.Left).ToList();
        await Assert.That(marks.Count).IsGreaterThan(0);
        await Assert.That(marks.Zip(marks.Skip(1)).All(p => p.First.Right < p.Second.Left)).IsTrue();
    }

    /// <summary>With one day alone there is no scale: the library's own marks say which day each is.</summary>
    [Test]
    public async Task A_chart_of_one_milestone_has_the_days_of_its_axis_as_asked()
    {
        var drawn = await Diagrams.DrawAsync("gantt\ndateFormat MM-DD\naxisFormat %d.%m\nRelease 05-25: milestone, m1, 05-25, 0d");

        await Assert.That(drawn.WhyNot).IsNull();
        await Assert.That(Diagrams.Words(drawn)).Contains("25.05").And.Contains("Release 05-25");
    }

    /// <summary>The plot ended before the name of its last milestone, so its edge went through the words.</summary>
    [Test]
    public async Task Milestones_on_near_days_with_a_date_in_their_names_are_drawn()
    {
        string[] days = ["01-05", "01-03", "01-02", "01-05", "01-08", "01-04", "01-09", "01-11"];
        var lines = string.Join('\n', days.Select((d, i) => $"Release {d}: milestone, m{i}, {d}, 0d"));

        var drawn = await Diagrams.DrawAsync($"gantt\ndateFormat MM-DD\nsection Releases\n{lines}");

        await Assert.That(drawn.WhyNot).IsNull();
    }

    [Test]
    [Arguments("%H:%M")]
    [Arguments("%-d %b")]
    public async Task A_form_the_app_does_not_know_is_said_and_the_librarys_days_stand(string format)
    {
        var drawn = await Diagrams.DrawAsync($"gantt\naxisFormat {format}\nOne :2026-01-05, 10d");

        await Assert.That(drawn.Picture!.Lacks).Contains("The axis is not written the way the text asks for.");
        await Assert.That(Diagrams.Words(drawn)).Contains("Jan 5");
    }
}
