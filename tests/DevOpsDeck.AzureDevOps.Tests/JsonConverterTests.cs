using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Tests;

public class JsonConverterTests
{
    private static IterationTimeFrame ReadTimeFrame(string json) =>
        JsonSerializer.Deserialize($$"""{ "timeFrame": {{json}} }""", AdoJsonContext.Default.TeamIterationAttributes)!.TimeFrame;

    [Test]
    [Arguments("\"past\"", IterationTimeFrame.Past)]
    [Arguments("\"current\"", IterationTimeFrame.Current)]
    [Arguments("\"Future\"", IterationTimeFrame.Future)]
    [Arguments("\"CURRENT\"", IterationTimeFrame.Current)]
    [Arguments("0", IterationTimeFrame.Past)]
    [Arguments("1", IterationTimeFrame.Current)]
    [Arguments("2", IterationTimeFrame.Future)]
    [Arguments("\"2\"", IterationTimeFrame.Future)]
    public async Task Enum_reads_name_or_number(string json, IterationTimeFrame expected)
    {
        await Assert.That(ReadTimeFrame(json)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("\"later\"")]
    [Arguments("\"\"")]
    [Arguments("17")]
    [Arguments("-5")]
    [Arguments("1.5")]
    [Arguments("null")]
    [Arguments("\"past,current\"")]
    public async Task Unknown_enum_values_map_to_Unknown(string json)
    {
        await Assert.That(ReadTimeFrame(json)).IsEqualTo(IterationTimeFrame.Unknown);
    }

    [Test]
    public async Task Enum_writes_camel_case_name()
    {
        var json = JsonSerializer.Serialize(new TeamIterationAttributes(null, null, IterationTimeFrame.Current), AdoJsonContext.Default.TeamIterationAttributes);

        await Assert.That(json).IsEqualTo("""{"timeFrame":"current"}""");
    }

    [Test]
    public async Task Enum_rejects_objects()
    {
        await Assert.That(() => ReadTimeFrame("{}")).Throws<JsonException>();
    }

    [Test]
    public async Task Enum_without_Unknown_member_is_refused()
    {
        var exception = await Assert.That(() => JsonSerializer.Deserialize("1", NoUnknownContext.Default.NoUnknown))
            .Throws<TypeInitializationException>();

        await Assert.That(exception!.InnerException!.Message).Contains("needs a member named Unknown");
    }

    [Test]
    [Arguments("\"2026-11-09T00:00:00Z\"", "2026-11-09T00:00:00.0000000+00:00")]
    [Arguments("\"2026-11-09T00:00:00\"", "2026-11-09T00:00:00.0000000+00:00")]
    [Arguments("\"2026-11-09T01:00:00+01:00\"", "2026-11-09T01:00:00.0000000+01:00")]
    [Arguments("\"2026-10-01T08:30:00.1234567Z\"", "2026-10-01T08:30:00.1234567+00:00")]
    [Arguments("\"2026-11-09\"", "2026-11-09T00:00:00.0000000+00:00")]
    [Arguments("\"/Date(1794182400000)/\"", "2026-11-09T00:00:00.0000000+00:00")]
    [Arguments("\"/Date(1794182400000+0100)/\"", "2026-11-09T00:00:00.0000000+00:00")]
    public async Task Dates_are_read_in_each_format(string json, string expected)
    {
        var attributes = JsonSerializer.Deserialize($$"""{ "startDate": {{json}} }""", AdoJsonContext.Default.TeamIterationAttributes)!;

        await Assert.That(attributes.StartDate!.Value.ToString("O", CultureInfo.InvariantCulture)).IsEqualTo(expected);
    }

    [Test]
    public async Task Null_date_is_null()
    {
        var attributes = JsonSerializer.Deserialize("""{ "startDate": null }""", AdoJsonContext.Default.TeamIterationAttributes)!;

        await Assert.That(attributes.StartDate).IsNull();
    }

    [Test]
    public async Task Bad_date_is_a_JsonException()
    {
        await Assert.That(() => JsonSerializer.Deserialize("""{ "startDate": "next tuesday" }""", AdoJsonContext.Default.TeamIterationAttributes))
            .Throws<JsonException>();
    }

    [Test]
    public async Task Unknown_members_are_ignored_and_names_are_case_insensitive()
    {
        var identity = JsonSerializer.Deserialize(
            """{ "ID": "x", "DisplayName": "Test User", "_links": { "avatar": {} }, "somethingNew": [1, 2] }""",
            AdoJsonContext.Default.IdentityRef)!;

        await Assert.That(identity.Id).IsEqualTo("x");
        await Assert.That(identity.DisplayName).IsEqualTo("Test User");
    }
}

[JsonConverter(typeof(TolerantEnumConverter<NoUnknown>))]
public enum NoUnknown
{
    One = 1,
}

[JsonSerializable(typeof(NoUnknown))]
internal sealed partial class NoUnknownContext : JsonSerializerContext;

/// <summary>The merge queue's reads: an auto-complete thread's property values and a status's iteration.</summary>
public class MergeQueueJsonTests
{
    [Test]
    [Arguments("{ \"$type\": \"System.Int32\", \"$value\": 1 }", "1")]
    [Arguments("{ \"$type\": \"System.String\", \"$value\": \"1\" }", "1")]
    [Arguments("{ \"$type\": \"System.Boolean\", \"$value\": true }", "true")]
    [Arguments("{ \"$value\": null }", null)]
    public async Task An_auto_complete_threads_value_is_read_as_text(string value, string? text)
    {
        var json = $$"""{ "id": 7, "isDeleted": false, "comments": [], "properties": { "CodeReviewThreadType": { "$type": "System.String", "$value": "AutoCompleteUpdate" }, "CodeReviewAutoCompleteNowSet": {{value}} } }""";

        var thread = JsonSerializer.Deserialize(json, AdoJsonContext.Default.GitPullRequestCommentThread)!;

        await Assert.That(thread.Properties!.CodeReviewThreadType!.Value).IsEqualTo("AutoCompleteUpdate");
        await Assert.That(thread.Properties.CodeReviewAutoCompleteNowSet!.Text).IsEqualTo(text);
    }

    [Test]
    public async Task A_statuss_iteration_is_kept_when_given()
    {
        var status = JsonSerializer.Deserialize(
            """{ "id": 3, "state": "pending", "context": { "genre": "release-train", "name": "position" }, "iterationId": 4 }""",
            AdoJsonContext.Default.GitPullRequestStatus)!;
        var without = JsonSerializer.Deserialize(
            """{ "id": 3, "state": "pending", "context": { "genre": "release-train", "name": "position" } }""",
            AdoJsonContext.Default.GitPullRequestStatus)!;

        await Assert.That(status.IterationId).IsEqualTo(4);
        await Assert.That(without.IterationId).IsNull();
    }
}
