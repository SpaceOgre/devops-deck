using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// A detail view model's actions on its selected row: each <see cref="Add(ActionDescriptor, Func{TSubject, ActionAvailability}?, Func{TSubject, ActionRequest})"/>
/// binds an <see cref="ActionDescriptor"/> to the action's typed <c>Check</c> and <c>Create</c> for the current subject
/// (the selected row's snapshot) and gives a <see cref="BoundAction"/> the view binds (<c>ActionButton.For</c>).
/// <see cref="Start"/> runs one by name (the palette, the keys, <c>--action</c>) and <see cref="Refresh"/> re-checks them
/// all when the selection or its data changes.
/// </summary>
/// <typeparam name="TSubject">What the actions act on: the selected row's snapshot.</typeparam>
public sealed class BoundActions<TSubject>
    where TSubject : class
{
    private readonly ActionPipeline _pipeline;
    private readonly Func<TSubject?> _subject;
    private readonly Action? _starting;
    private readonly Func<ActiveConnection>? _connection;
    private readonly List<BoundAction> _all = [];

    /// <param name="pipeline">Runs each request (the confirm dialog, the send, the toast).</param>
    /// <param name="subject">The current subject; null while nothing is selected (every action is then off, without a reason).</param>
    /// <param name="starting">Told when an action starts: the selected row is the user's from then on (<c>RowSelection.Claim</c>).</param>
    /// <param name="connection">The project the subject is in, which each request then names (<see cref="ActionRequest.Connection"/>).</param>
    public BoundActions(ActionPipeline pipeline, Func<TSubject?> subject, Action? starting = null, Func<ActiveConnection>? connection = null)
    {
        _connection = connection;
        _starting = starting;
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _subject = subject ?? throw new ArgumentNullException(nameof(subject));
    }

    /// <summary>Every action added, in the order added.</summary>
    public IReadOnlyList<BoundAction> All => _all;

    /// <summary>Adds an action whose request is built at once.</summary>
    /// <param name="action">Its name, palette title, label and shortcut.</param>
    /// <param name="check">Whether it applies to the subject; null: always (open in the browser).</param>
    /// <param name="create">The request for the subject.</param>
    public BoundAction Add(ActionDescriptor action, Func<TSubject, ActionAvailability>? check, Func<TSubject, ActionRequest> create)
    {
        ArgumentNullException.ThrowIfNull(create);
        return Add(action, check, subject => Task.FromResult<ActionRequest?>(create(subject)));
    }

    /// <summary>
    /// Adds an action whose request needs something read first (who is signed in). <paramref name="create"/> gives null
    /// when it cannot be built; it has then reported why itself (<see cref="ActionPipeline.UserIdAsync"/> does), and
    /// nothing is sent. It is called on the subject as selected when the action starts: anything it takes from the
    /// selection besides the subject, it takes before its first await.
    /// </summary>
    public BoundAction Add(ActionDescriptor action, Func<TSubject, ActionAvailability>? check, Func<TSubject, Task<ActionRequest?>> create)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(create);
        var bound = new BoundAction(action, () => _subject() is { } subject ? check?.Invoke(subject) ?? ActionAvailability.Available : null, () => RunAsync(action, check, create));
        _all.Add(bound);
        return bound;
    }

    /// <summary>
    /// Starts the action named <paramref name="name"/> (<see cref="ActionDescriptor.Is"/>). False when no action has that
    /// name or it cannot run now; it then sends nothing.
    /// </summary>
    public bool Start(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var bound = _all.FirstOrDefault(a => a.Action.Is(name));
        if (bound is not null && (bound.Command.IsRunning || (_pipeline.IsBusy && bound.CanRun)))
        {
            // Still running (its dialog open, or being sent), or another action is: nothing starts, and the notice says so.
            _pipeline.ReportBusy();
            return false;
        }

        if (bound is null || !bound.Command.CanExecute(null))
        {
            return false;
        }

        bound.Command.Execute(null);
        return true;
    }

    /// <summary>Whether the action named <paramref name="name"/> applies to the subject now; false for an unknown name.</summary>
    public bool CanRun(string name) => _all.FirstOrDefault(a => a.Action.Is(name))?.CanRun == true;

    /// <summary>Re-checks every action: the selection or its data changed.</summary>
    public void Refresh()
    {
        foreach (var bound in _all)
        {
            bound.Refresh();
        }
    }

    private async Task RunAsync(ActionDescriptor action, Func<TSubject, ActionAvailability>? check, Func<TSubject, Task<ActionRequest?>> create)
    {
        if (_subject() is not { } subject || check?.Invoke(subject) is { CanRun: false })
        {
            return;
        }

        _starting?.Invoke();
        var connection = _connection?.Invoke();
        _pipeline.Pressed?.Invoke();
        if (await create(subject) is { } request)
        {
            // A descriptor says whether its action may be direct: a confirmed one never builds a direct request (it may build
            // a local one: open in the browser); a direct one may still ask first when its way back is not known (a move to a
            // completed state, an earlier assignee the app cannot name).
            if (request.Kind == ActionKind.Direct && action.Kind != ActionKind.Direct)
            {
                throw new InvalidOperationException($"{action.Name} is {action.Kind}, but its request is {request.Kind}.");
            }

            await _pipeline.RunAsync((request.Name is null ? request with { Name = action.Name } : request).OrOn(connection));
        }
    }
}

/// <summary>
/// One action on the selected row, as the detail pane shows it: its <see cref="Action"/> (label, key, tooltip), the
/// <see cref="Command"/> for its button (disabled when it does not apply) and why it does not (<see cref="UnavailableReason"/>).
/// Made by <see cref="BoundActions{TSubject}.Add(ActionDescriptor, Func{TSubject, ActionAvailability}?, Func{TSubject, ActionRequest})"/>;
/// what it says is worked out from the current selection whenever it is read.
/// </summary>
public sealed class BoundAction : ObservableObject
{
    private readonly Func<ActionAvailability?> _availability;

    internal BoundAction(ActionDescriptor action, Func<ActionAvailability?> availability, Func<Task> run)
    {
        Action = action;
        _availability = availability;
        Command = new AsyncRelayCommand(run, () => CanRun);
    }

    /// <summary>The action's name, palette title, label and shortcut.</summary>
    public ActionDescriptor Action { get; }

    /// <summary>Starts it on the selected row (through the confirm dialog); cannot execute when it does not apply.</summary>
    public IAsyncRelayCommand Command { get; }

    /// <summary>Whether it applies to the selected row, and if not why; null while nothing is selected.</summary>
    public ActionAvailability? Availability => _availability();

    /// <summary>Whether it applies to the selected row.</summary>
    public bool CanRun => Availability?.CanRun == true;

    /// <summary>Why it does not apply to the selected row; null when it does or nothing is selected.</summary>
    public string? UnavailableReason => Availability is { CanRun: false } availability ? availability.Reason : null;

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Availability));
        OnPropertyChanged(nameof(CanRun));
        OnPropertyChanged(nameof(UnavailableReason));
        Command.NotifyCanExecuteChanged();
    }
}
