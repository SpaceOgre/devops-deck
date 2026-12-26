using DevOpsDeck.App.Shared.About;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// The licences beside the page, as a help topic is (kind <see cref="ItemKind"/>, one item). Its read is the text the app
/// holds, no request, and only when it is shown; it needs no connection and stays open when the connection changes.
/// </summary>
public sealed class LicencesTab : ItemTab<IReadOnlyList<LicenceRow>>
{
    public const string ItemKind = "licences";

    private readonly LicencesViewModel _licences;

    public LicencesTab(AppServices services)
        : base(Ref, services?.Time!, LicencesViewModel.Title, "About", KindIcons.Settings)
    {
        ArgumentNullException.ThrowIfNull(services);
        _licences = new LicencesViewModel(services);
        Title = LicencesViewModel.Title;
    }

    /// <summary>The one item of the kind.</summary>
    public static new ItemRef Ref { get; } = new(ItemKind, ItemKind);

    /// <summary>The kind's keys: none of its own.</summary>
    public static KeyKind Keys { get; } = new("licences", (_, _) => null);

    public override ActiveConnection? Connection => null;

    public override object Content => _licences;

    public override bool HasLinkKeys => false;

    public override bool HasBrowserPage => false;

    public override IReadOnlyList<FooterKey> FooterKeys { get; } = [new("Ctrl+C", "copy all")];

    public static LicencesTab? Open(FeatureContext context, string id)
    {
        ArgumentNullException.ThrowIfNull(context);
        return id == ItemKind ? new LicencesTab(context.Services) : null;
    }

    protected override bool StartContentAction(string name) => _licences.StartAction(name);

    protected override Task<IReadOnlyList<LicenceRow>> ReadAsync(CancellationToken cancellationToken) =>
        Task.Run(() => LicencesViewModel.RowsOf(LicenceText.Of(typeof(LicencesTab).Assembly)), cancellationToken);

    protected override void Apply(IReadOnlyList<LicenceRow> data) => _licences.Rows = data;
}
