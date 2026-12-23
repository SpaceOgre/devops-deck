using System.Collections;
using System.Globalization;
using System.Text;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// Query string parameters for one call, written with a collection initializer:
/// <c>new AdoQuery { { "$top", "100" } }</c>. Names and values are escaped when the URL is built;
/// a <see langword="null"/> value leaves the parameter out. <c>api-version</c> is added by <see cref="AdoHttp"/>.
/// </summary>
public sealed class AdoQuery : IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> _parameters = [];

    /// <summary>Adds a parameter, unless <paramref name="value"/> is <see langword="null"/>.</summary>
    public void Add(string name, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (value is not null)
        {
            _parameters.Add(new(name, value));
        }
    }

    /// <summary>A time as the list endpoints take it: UTC, to the second (<c>2026-12-15T09:41:00Z</c>).</summary>
    public static string Utc(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Copies this query and adds or replaces one parameter.</summary>
    internal AdoQuery With(string name, string value)
    {
        var copy = new AdoQuery();
        foreach (var parameter in _parameters)
        {
            if (!string.Equals(parameter.Key, name, StringComparison.Ordinal))
            {
                copy._parameters.Add(parameter);
            }
        }

        copy._parameters.Add(new(name, value));
        return copy;
    }

    /// <summary>Writes the escaped <c>name=value</c> pairs joined by <c>&amp;</c>, appending to <paramref name="builder"/>.</summary>
    internal void AppendTo(StringBuilder builder)
    {
        foreach (var (name, value) in _parameters)
        {
            if (builder.Length > 0 && builder[^1] != '?')
            {
                builder.Append('&');
            }

            // "$top" stays readable: '$' is allowed in a query string.
            builder.Append(Uri.EscapeDataString(name).Replace("%24", "$", StringComparison.Ordinal))
                .Append('=')
                .Append(Uri.EscapeDataString(value));
        }
    }

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _parameters.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
