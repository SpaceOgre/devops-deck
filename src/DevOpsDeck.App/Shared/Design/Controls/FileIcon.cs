using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A file's icon: the shape and colour of its kind (<see cref="FileType"/>). The theme picks both from the kind's
/// pseudo-class; the class <c>muted</c> greys it, as it greys the text of a viewed file.
/// </summary>
public class FileIcon : GlyphIcon
{
    public static readonly StyledProperty<FileKind> KindProperty =
        AvaloniaProperty.Register<FileIcon, FileKind>(nameof(Kind), FileKind.Other);

    public FileIcon() => Show(FileKind.Other);

    public FileKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(FileIcon);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty)
        {
            Show(change.GetNewValue<FileKind>());
        }
    }

    private void Show(FileKind shown)
    {
        foreach (var type in FileType.All)
        {
            PseudoClasses.Set(PseudoClass(type.Kind), type.Kind == shown);
        }
    }

    private static string PseudoClass(FileKind kind) => kind switch
    {
        FileKind.CSharp => ":csharp",
        FileKind.TypeScript => ":typescript",
        FileKind.Markup => ":markup",
        FileKind.Style => ":style",
        FileKind.Config => ":config",
        FileKind.Project => ":project",
        FileKind.Sql => ":sql",
        FileKind.Script => ":script",
        FileKind.Text => ":text",
        FileKind.Image => ":image",
        FileKind.Code => ":code",
        FileKind.Other => ":other",
    };
}
