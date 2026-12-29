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
    // Microsoft Entra's error numbers, each as Microsoft's page describes it (see azure-cli.md). Those that say that the
    // person is not known in the tenant, or that there is no such tenant.
    private static readonly HashSet<int> _otherCompany = [50020, 50034, 51004, 90002, 90072];

    // Those that signing in again does not change: a policy, the account, the app or the resource, or a consent that is missing.
    private static readonly HashSet<int> _notLetIn =
    [
        50053, 50057, 50097, 50105, 50129, 50131, 53000, 53001, 53002, 53003, 53011, 65001, 65004, 65005, 90094, 500011, 500014, 500021, 500022,
        530032, 530034, 530035, 650052, 650056, 650057, 700016, 7000112,
    ];

    // Those that signing in again repairs: a sign-in, a password or a second factor that is missing or has expired.
    private static readonly HashSet<int> _signInAgain =
        [50055, 50058, 50072, 50074, 50076, 50078, 50079, 50089, 50126, 50132, 50133, 50140, 50144, 50173, 53004, 70008, 70043, 700082, 700084];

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
            : numbers.Any(_signInAgain.Contains) ? new AzureCliProblem.NotSignedIn(tenant)
            : numbers.Length > 0 ? new AzureCliProblem.OtherError(numbers[0])
            : _noNetwork.Any(w => errors.Contains(w, StringComparison.OrdinalIgnoreCase)) ? new AzureCliProblem.NotAsked(AdoErrorKind.Network)
            : errors.Contains("az login", StringComparison.OrdinalIgnoreCase) ? new AzureCliProblem.NotSignedIn(null)
            : new AzureCliProblem.NotUnderstood();
    }

    [GeneratedRegex(@"AADSTS(\d{1,9})(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex EntraError();
}
