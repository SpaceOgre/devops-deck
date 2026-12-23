using Avalonia.Controls;
using DevOpsDeck.App.Shared.Notifications;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What a feature slice's <c>XxxFeature.Register</c> receives: add pages, their views, palette commands and the kinds of item
/// they can show beside the selection.
/// </summary>
public sealed class ShellBuilder
{
    public FeatureRegistry Registry { get; } = new();

    public ViewLocator Views { get; } = new();

    public void AddPage(PageDefinition page) => Registry.AddPage(page);

    /// <summary>Shows <typeparamref name="TViewModel"/> with the view <paramref name="createView"/> makes.</summary>
    public void AddView<TViewModel>(Func<Control> createView)
        where TViewModel : class => Views.Register<TViewModel>(createView);

    /// <summary>Registers how the slice shows its own kind of item beside the selection (see <see cref="ItemKindDefinition"/>).</summary>
    public void AddItemKind(ItemKindDefinition kind) => Registry.AddItemKind(kind);

    /// <summary>Adds a group of the palette's search (see <see cref="PaletteSearchSource"/>).</summary>
    public void AddSearchSource(PaletteSearchSource source) => Registry.AddSearchSource(source);

    /// <summary>Registers one kind of notification the slice finds in its own list (see <see cref="NotificationFeed"/>).</summary>
    public void AddNotificationKind(NotificationFeed feed) => Registry.AddNotificationKind(feed);

    /// <summary>Registers palette commands that apply on every page (see <see cref="FeatureRegistry.AddCommands"/>).</summary>
    public void AddCommands(Func<FeatureContext, IEnumerable<PaletteCommand>> source) => Registry.AddCommands(source);

    /// <summary>Registers the palette commands of the slice's page, listed only while it is shown (see <see cref="FeatureRegistry.AddPageCommands"/>).</summary>
    public void AddPageCommands(string pageKey, Func<FeatureContext, IEnumerable<PaletteCommand>> source) => Registry.AddPageCommands(pageKey, source);

    /// <summary>Registers the palette commands on one subject, the slice's detail view model (see <see cref="FeatureRegistry.AddSubjectCommands"/>).</summary>
    public void AddSubjectCommands(Func<FeatureContext, object, IEnumerable<PaletteCommand>> source) => Registry.AddSubjectCommands(source);
}
