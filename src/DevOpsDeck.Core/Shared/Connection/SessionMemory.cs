namespace DevOpsDeck.App.Shared.Connection;

/// <summary>One object of each type, kept in memory only (see <see cref="ActiveConnection.Memory"/>).</summary>
public sealed class SessionMemory
{
    private readonly Dictionary<Type, object> _values = [];
    private readonly Lock _gate = new();

    public T Get<T>(Func<T> create)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(create);
        lock (_gate)
        {
            if (!_values.TryGetValue(typeof(T), out var value))
            {
                _values[typeof(T)] = value = create();
            }

            return (T)value;
        }
    }
}
