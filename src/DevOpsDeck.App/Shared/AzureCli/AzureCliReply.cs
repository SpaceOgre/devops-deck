using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>What <c>az account get-access-token</c> prints, as far as the app reads it.</summary>
internal sealed class AzureCliOutput
{
    [JsonPropertyName("accessToken")]
    public string? AccessToken { get; set; }

    /// <summary>Seconds since 1970, in UTC. The <c>expiresOn</c> beside it is a local time without its offset: not read.</summary>
    [JsonPropertyName("expires_on")]
    public long? ExpiresOn { get; set; }

    [JsonPropertyName("tenant")]
    public string? Tenant { get; set; }
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(AzureCliOutput))]
internal sealed partial class AzureCliJsonContext : JsonSerializerContext;

/// <summary>
/// Turns what the Azure CLI wrote into one of the few outcomes the app knows. The text itself goes no further: not into a
/// message, an exception or the log.
/// </summary>
internal static partial class AzureCliReply
{
    // Microsoft Entra's error numbers that say the person is not known in the tenant, or that there is no such tenant.
    private static readonly HashSet<int> _otherCompany = [50020, 50034, 90002, 90072];

    // Those that signing in again does not change: a policy that gives no token, or an account that is off or not let in.
    private static readonly HashSet<int> _notLetIn = [50057, 50105, 53000, 53001, 53002, 53003, 53004, 530031, 530032, 530033];

    private static readonly string[] _noNetwork =
        ["Max retries exceeded", "Failed to establish a new connection", "NameResolutionError", "getaddrinfo failed", "Connection aborted", "ConnectionError"];

    private static readonly SearchValues<char> _tokenCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~+/=");

    public static AzureCliAnswer Read(int exitCode, ReadOnlySpan<byte> output, string errors, AdoOrganization organization, Guid? tenant) =>
        exitCode == 0 ? ReadToken(output, organization, tenant) : ReadProblem(errors, organization, tenant);

    private static AzureCliAnswer ReadToken(ReadOnlySpan<byte> output, AdoOrganization organization, Guid? tenant)
    {
        AzureCliOutput? read;
        try
        {
            read = JsonSerializer.Deserialize(output, AzureCliJsonContext.Default.AzureCliOutput);
        }
        catch (JsonException)
        {
            return new AzureCliProblem.NotUnderstood();
        }

        if (read is not { AccessToken: { Length: > 0 } token, ExpiresOn: > 0 and < 253402300800 and var ends } || token.AsSpan().ContainsAnyExcept(_tokenCharacters))
        {
            return new AzureCliProblem.NotUnderstood();
        }

        return tenant is { } asked && Guid.TryParse(read.Tenant, out var got) && got != asked
            ? new AzureCliProblem.OtherCompany(organization.Name, tenant)
            : new AzureCliToken(token, DateTimeOffset.FromUnixTimeSeconds(ends));
    }

    private static AzureCliProblem ReadProblem(string errors, AdoOrganization organization, Guid? tenant)
    {
        int[] numbers = [.. EntraError().Matches(errors).Select(m => int.Parse(m.Groups[1].ValueSpan, System.Globalization.CultureInfo.InvariantCulture))];
        return numbers.Any(_otherCompany.Contains) ? new AzureCliProblem.OtherCompany(organization.Name, tenant)
            : numbers.Any(_notLetIn.Contains) ? new AzureCliProblem.NotLetIn(organization.Name)
            : numbers.Length > 0 ? new AzureCliProblem.NotSignedIn(tenant)
            : _noNetwork.Any(w => errors.Contains(w, StringComparison.OrdinalIgnoreCase)) ? new AzureCliProblem.NotAsked(AdoErrorKind.Network)
            : errors.Contains("az login", StringComparison.OrdinalIgnoreCase) ? new AzureCliProblem.NotSignedIn(null)
            : new AzureCliProblem.NotUnderstood();
    }

    [GeneratedRegex(@"AADSTS(\d{1,9})", RegexOptions.CultureInvariant)]
    private static partial Regex EntraError();
}
