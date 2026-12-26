using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.About;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>One row of the licences' list: a part's name, its packages, or a piece of its text.</summary>
public abstract record LicenceRow(string Text);

/// <inheritdoc />
public sealed record LicenceHeading(string Text) : LicenceRow(Text);

/// <inheritdoc />
public sealed record LicencePackages(string Text) : LicenceRow(Text);

/// <inheritdoc />
public sealed record LicencePiece(string Text) : LicenceRow(Text);

/// <summary>
/// The licences beside the page: the app's own and those of the work of others in it, from the texts the app holds. A long
/// list of short rows, of which the view draws those in sight.
/// </summary>
public sealed partial class LicencesViewModel(AppServices services) : ObservableObject
{
    public const string Title = AboutWords.Licences;

    [ObservableProperty]
    public partial IReadOnlyList<LicenceRow> Rows { get; set; } = [];

    /// <summary>Everything, for Ctrl+C: a part of one piece is copied by selecting it.</summary>
    public string All => string.Join("\n\n", Rows.Select(r => r.Text));

    public static IReadOnlyList<LicenceRow> RowsOf(IReadOnlyList<LicenceSection> sections)
    {
        List<LicenceRow> rows = [];
        foreach (var section in sections)
        {
            rows.Add(new LicenceHeading(section.Title));
            if (section.Packages.Count > 0)
            {
                rows.Add(new LicencePackages(string.Join('\n', section.Packages)));
            }

            rows.AddRange(section.Texts.Select(t => new LicencePiece(t)));
        }

        return rows;
    }

    /// <summary>Copy id and Copy link (Ctrl+C, Ctrl+Shift+C) copy all of it: it has no id or web page.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name is not (CopyActions.IdName or CopyActions.LinkName) || Rows.Count == 0)
        {
            return false;
        }

        _ = services.Actions.RunAsync(ActionRequest.Copy("the licences", All, "Copied the licences", services.Clipboard.SetTextAsync));
        return true;
    }
}
