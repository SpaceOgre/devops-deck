using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.MyWork;

/// <summary>Registers the "My work" home page, first on the rail.</summary>
public static class MyWorkFeature
{
    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddPage(new PageDefinition(
            MainWindowViewModel.HomePage,
            "My work",
            KindIcons.Home,
            RailPlacement.Top,
            context => new MyWorkViewModel(context.Services, context.Panes, new LeftOutLine(context.Services, shell.Registry, context.Navigator)))
        {
            RequiresConnection = true,
            BlockTurnedOff = (settings, block) =>
                settings.PageOptions.IsBlockOff(block) ? HomeBlocks.All.FirstOrDefault(b => b.Key == block)?.Title : null,
            Shape = settings => string.Join(',', HomeBlocks.SwitchedOn(settings.PageOptions)),
        });
        shell.AddView<MyWorkViewModel>(() => new MyWorkView());
    }
}
