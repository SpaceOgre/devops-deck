using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// Picks the view for a view model from an explicit table filled by the feature slices: no reflection, no
/// <c>Type.GetType</c> or <c>Activator</c>, so it is Native AOT safe. A view model without a view shows its
/// type name, which makes a missing registration obvious.
/// </summary>
public sealed class ViewLocator : IDataTemplate
{
    private readonly Dictionary<Type, Func<Control>> _views = [];

    public void Register<TViewModel>(Func<Control> createView)
        where TViewModel : class
    {
        ArgumentNullException.ThrowIfNull(createView);
        _views[typeof(TViewModel)] = createView;
    }

    public Control? Build(object? param)
    {
        if (param is null)
        {
            return null;
        }

        return _views.TryGetValue(param.GetType(), out var create)
            ? create()
            : new TextBlock { Text = $"No view registered for {param.GetType().Name}." };
    }

    public bool Match(object? data) => data is not null && _views.ContainsKey(data.GetType());
}
