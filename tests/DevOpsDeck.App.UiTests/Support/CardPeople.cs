using Avalonia.Media;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.UiTests.Support;

/// <summary>
/// An <see cref="IAvatarSource"/> for person card tests: no picture anywhere, the facts given per id, and a count of every
/// picture asked for (a card asks none from the network, only <see cref="GetLargeAsync"/>).
/// </summary>
internal sealed class CardPeople(IReadOnlyDictionary<string, PersonFacts>? facts = null) : IAvatarSource
{
    public int NetworkAsks { get; private set; }

    public int LargeAsks { get; private set; }

#pragma warning disable CS0067 // nothing is learned in these tests
    public event EventHandler<string>? DescriptorLearned;
#pragma warning restore CS0067

    public PersonKey Resolve(PersonKey person) => person;

    public IImage? Peek(PersonKey person) => null;

    public Task<IImage?> GetAsync(PersonKey person, CancellationToken cancellationToken)
    {
        NetworkAsks++;
        return Task.FromResult<IImage?>(null);
    }

    public PersonFacts Facts(PersonKey person) =>
        person.Id is { } id && facts?.TryGetValue(id, out var known) == true ? known : PersonFacts.None;

    public Task<IImage?> GetLargeAsync(PersonKey person, CancellationToken cancellationToken)
    {
        LargeAsks++;
        return Task.FromResult<IImage?>(null);
    }

    public Task ClearAsync(string connectionKey) => Task.CompletedTask;
}

/// <summary>Records what a card copies.</summary>
internal sealed class RecordingCardActions : IPersonCardActions
{
    public List<(string What, string Text)> Copied { get; } = [];

    public void Copy(string what, string text) => Copied.Add((what, text));
}
