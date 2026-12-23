using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Connect;

/// <summary>Registers the Connect page: not on the rail; shown when there is no connection, or by Settings' Switch….</summary>
public static class ConnectFeature
{
    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddPage(new PageDefinition(
            MainWindowViewModel.ConnectPage,
            "Connect",
            KindIcons.Settings,
            RailPlacement.None,
            context => new ConnectViewModel(context.Services, context.Navigator))
        {
            RecreateOnConnectionChange = true,
        });
        shell.AddView<ConnectViewModel>(() => new ConnectView());
    }
}
