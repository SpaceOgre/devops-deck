namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>A failed test as the pane lists it: its name, where it is, its error's first lines and the stack, as plain text.</summary>
/// <param name="Name">The test's name (its title, else its automated name).</param>
/// <param name="Container">The containing class and file or assembly as given (<c>Orders.Tests.CartTests · Orders.Tests.dll</c>), or null.</param>
/// <param name="Duration">How long it ran, or null.</param>
/// <param name="Message">The error message's first lines (cleaned), or null.</param>
/// <param name="Stack">The stack trace (cleaned, folded in the pane), or null.</param>
/// <param name="WebUrl">The page it opens in the browser: its test run's, when on the organisation's host; else null.</param>
public sealed record FailedTest(string Name, string? Container, TimeSpan? Duration, string? Message, string? Stack, Uri? WebUrl)
{
    /// <summary>Its test run's id.</summary>
    public int RunId { get; init; }

    /// <summary>The result's id within its test run: with <see cref="RunId"/>, what tells two cases of one parameterised test apart.</summary>
    public int ResultId { get; init; }

    /// <summary>Its containing class (<c>Orders.Tests.CartTests</c>), or null when its names do not say.</summary>
    public string? ClassName { get; init; }

    /// <summary>The test assembly it is in (<see cref="RunTestRules.AssemblyName"/>), or null.</summary>
    public string? Assembly { get; init; }

    /// <summary>The message was longer than <see cref="Message"/>.</summary>
    public bool IsMessageCut { get; init; }

    /// <summary>The stack was longer than <see cref="Stack"/>.</summary>
    public bool IsStackCut { get; init; }

    /// <summary>The duration as the pane shows it, or null.</summary>
    public string? DurationText => Duration is { } d ? RunTestRules.DurationText(d) : null;
}

/// <summary>How much of a failed test's texts is kept.</summary>
/// <param name="MessageLines">The most lines of its message.</param>
/// <param name="MessageChars">The most characters of its message.</param>
/// <param name="StackChars">The most characters of its stack.</param>
public sealed record TestTextLimits(int MessageLines, int MessageChars, int StackChars)
{
    /// <summary>For a list of tests, each with its message's first lines.</summary>
    public static TestTextLimits List { get; } = new(RunTestRules.MaxMessageLines, RunTestRules.MaxMessageChars, RunTestRules.MaxStackChars);

    /// <summary>For a page of one test: its message as good as whole.</summary>
    public static TestTextLimits Page { get; } = new(MessageLines: 200, MessageChars: 10_000, StackChars: 10_000);
}
