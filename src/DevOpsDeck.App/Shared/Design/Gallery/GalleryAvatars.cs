using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>
/// The gallery's avatar source: <see cref="WithPicture"/> has a bundled invented picture (drawn by
/// tools/fixtures/make_avatars.py), everyone else none, to show the initials. Never goes to the network.
/// </summary>
internal sealed class GalleryAvatars : IAvatarSource
{
    /// <summary>The one person with a picture.</summary>
    public static readonly PersonKey WithPicture = new("gallery-picture", "Sasha Sample", Descriptor: "aad.Z2FsbGVyeS1waWN0dXJl");

    private static readonly Uri _asset = new("avares://DevOpsDeck/Shared/Design/Gallery/sample-avatar.png");

    private readonly Lazy<IImage> _picture = new(() =>
    {
        using var stream = AssetLoader.Open(_asset);
        return Bitmap.DecodeToWidth(stream, AvatarSource.DecodeWidth, BitmapInterpolationMode.HighQuality);
    });

#pragma warning disable CS0067 // the gallery learns no descriptors
    public event EventHandler<string>? DescriptorLearned;
#pragma warning restore CS0067

    public PersonKey Resolve(PersonKey person) => person;

    public IImage? Peek(PersonKey person) => Equals(person, WithPicture) ? _picture.Value : null;

    /// <summary>The signed-in user in the gallery's cards.</summary>
    public static readonly PersonKey Me = new("7b1d2e00-0000-4000-8000-000000000001", "Alex Example");

    private readonly Lazy<IImage> _large = new(() =>
    {
        using var stream = AssetLoader.Open(_asset);
        return Bitmap.DecodeToWidth(stream, AvatarSource.CardDecodeWidth, BitmapInterpolationMode.HighQuality);
    });

    public PersonFacts Facts(PersonKey person) =>
        Equals(person, WithPicture) ? new PersonFacts("sasha.sample@example.com", false)
        : Equals(person, Me) ? new PersonFacts("alex.example@example.com", true)
        : PersonFacts.None;

    public Task<IImage?> GetLargeAsync(PersonKey person, CancellationToken cancellationToken) =>
        Task.FromResult<IImage?>(Equals(person, WithPicture) ? _large.Value : null);

    public Task<IImage?> GetAsync(PersonKey person, CancellationToken cancellationToken) => Task.FromResult(Peek(person));

    public Task ClearAsync(string connectionKey) => Task.CompletedTask;
}
