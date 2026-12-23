namespace DevOpsDeck.App.Tests.Support;

/// <summary>Small invented Azure DevOps answers for view model tests.</summary>
internal static class SampleJson
{
    public const string Token = "test-token-0123456789abcdef";

    public const string ConnectionData =
        """
        { "authenticatedUser": { "id": "0a1b2c3d-0000-4000-8000-000000000001", "subjectDescriptor": "aad.VGVzdC1Vc2Vy", "providerDisplayName": "Test User", "isActive": true,
          "properties": { "Account": { "$type": "System.String", "$value": "test.user@example.test" } } },
          "instanceId": "0a1b2c3d-0000-4000-8000-0000000000f1", "deploymentId": "0a1b2c3d-0000-4000-8000-0000000000f2" }
        """;

    public const string Projects =
        """
        { "count": 2, "value": [
          { "id": "0a1b2c3d-0000-4000-8000-000000000102", "name": "Zeta Project", "state": "wellFormed", "revision": 1, "visibility": "private" },
          { "id": "0a1b2c3d-0000-4000-8000-000000000101", "name": "Sample Project", "state": "wellFormed", "revision": 1, "visibility": "private" } ] }
        """;

    public const string Teams =
        """
        { "count": 2, "value": [
          { "id": "0a1b2c3d-0000-4000-8000-000000000201", "name": "Alpha Team", "projectId": "0a1b2c3d-0000-4000-8000-000000000101" },
          { "id": "0a1b2c3d-0000-4000-8000-000000000202", "name": "Sample Project Team", "projectId": "0a1b2c3d-0000-4000-8000-000000000101" } ] }
        """;

    public const string Iterations =
        """
        { "count": 3, "value": [
          { "id": "0a1b2c3d-0000-4000-8000-000000000301", "name": "Sprint 7", "attributes": { "startDate": "2026-11-09T00:00:00Z", "finishDate": "2026-11-27T00:00:00Z", "timeFrame": "past" } },
          { "id": "0a1b2c3d-0000-4000-8000-000000000302", "name": "Sprint 8", "attributes": { "startDate": "2026-11-23T00:00:00Z", "finishDate": "2026-12-11T00:00:00Z", "timeFrame": "past" } },
          { "id": "0a1b2c3d-0000-4000-8000-000000000303", "name": "Sprint 9", "attributes": { "startDate": "2026-12-07T00:00:00Z", "finishDate": "2026-12-25T00:00:00Z", "timeFrame": "current" } } ] }
        """;

    public static RouteHandler Organisation() =>
        new RouteHandler()
            .Json("_apis/connectionData", ConnectionData)
            .Json("_apis/projects", Projects)
            .Json("_apis/projects/0a1b2c3d-0000-4000-8000-000000000101/teams", Teams)
            .Json("_apis/projects/0a1b2c3d-0000-4000-8000-000000000102/teams", """{ "count": 0, "value": [] }""")
            .Json("Sample%20Project/Sample%20Project%20Team/_apis/work/teamsettings/iterations", Iterations);
}
