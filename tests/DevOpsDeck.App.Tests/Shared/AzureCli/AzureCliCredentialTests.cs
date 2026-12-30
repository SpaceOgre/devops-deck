using System.Net.Http.Headers;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Shared.AzureCli;

/// <summary>The token's life: one question for all, renewed before its end, refused, not to be had, and forgotten.</summary>
public class AzureCliCredentialTests
{
    private static readonly Guid _me = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000001");
    private static readonly Guid _tenant = Guid.Parse("0a1b2c3d-0000-4000-8000-0000000000aa");

    [Test]
    public async Task Everybody_who_needs_a_token_waits_for_the_one_question()
    {
        using var test = new Setup();
        var hold = new TaskCompletionSource();
        test.Cli.Until = hold.Task;

        var all = Enumerable.Range(0, 20).Select(_ => test.GetAsync()).ToList();
        hold.SetResult();

        await Assert.That((await Task.WhenAll(all)).Distinct()).IsEquivalentTo(["token-1"]);
        await Assert.That(test.Cli.Asked).IsEquivalentTo([(Guid?)_tenant]);
        await Assert.That(test.Checked).IsEquivalentTo(["token-1"]);
    }

    [Test]
    public async Task One_who_stops_waiting_does_not_end_the_question_of_the_others()
    {
        using var test = new Setup();
        var hold = new TaskCompletionSource();
        test.Cli.Until = hold.Task;
        using var stop = new CancellationTokenSource();
        var first = test.Credential.GetAuthorizationAsync(stop.Token).AsTask();
        var second = test.GetAsync();

        await stop.CancelAsync();
        await Assert.That(() => first).Throws<OperationCanceledException>();
        hold.SetResult();

        await Assert.That(await second).IsEqualTo("token-1");
        await Assert.That(test.Cli.Ended).IsEqualTo(0);
    }

    [Test]
    public async Task It_is_renewed_before_its_end_while_the_old_one_is_still_used()
    {
        using var test = new Setup();
        await test.GetAsync();
        test.Time.Advance(TimeSpan.FromMinutes(55));
        await Assert.That(await test.GetAsync()).IsEqualTo("token-1");
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(1);

        test.Time.Advance(TimeSpan.FromMinutes(1.5));
        var hold = new TaskCompletionSource();
        test.Cli.Until = hold.Task;
        await Assert.That(await test.GetAsync()).IsEqualTo("token-1");
        await Assert.That(await test.GetAsync()).IsEqualTo("token-1");
        hold.SetResult();
        await test.Credential.TryAgainAsync();

        await Assert.That(await test.GetAsync()).IsEqualTo("token-2");
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(2);
        await Assert.That(test.Problems).IsEqualTo(0);
    }

    [Test]
    public async Task An_early_renewal_that_fails_is_told_only_once_the_token_has_ended()
    {
        using var test = new Setup();
        await test.GetAsync();
        test.Cli.Answer = () => new AzureCliProblem.NotSignedIn(null);
        test.Time.Advance(TimeSpan.FromMinutes(57));

        await Assert.That(await test.GetAsync()).IsEqualTo("token-1");
        await test.Credential.TryAgainAsync();
        await Assert.That(test.Credential.Problem).IsNull();
        await Assert.That(await test.GetAsync()).IsEqualTo("token-1");

        test.Time.Advance(TimeSpan.FromMinutes(3));
        await Assert.That((await test.FailAsync()).Message).IsEqualTo("Your Azure CLI sign-in has expired. Run az login --allow-no-subscriptions in a terminal, then try again.");
        await Assert.That(test.Credential.Problem).IsEqualTo(new AzureCliProblem.Expired(null));
        await Assert.That(test.Problems).IsEqualTo(1);
    }

    [Test]
    public async Task What_fails_is_not_asked_again_before_a_pause_that_grows_unless_the_person_asks()
    {
        using var test = new Setup();
        test.Cli.Answer = () => new AzureCliProblem.NotInstalled();
        for (var i = 0; i < 10; i++)
        {
            await test.FailAsync();
        }

        await Assert.That(test.Cli.Asked.Count).IsEqualTo(1);

        // 30 s, then a minute, then two.
        foreach (var (seconds, asked) in ((int, int)[])[(29, 1), (2, 2), (31, 2), (30, 3), (90, 3), (31, 4)])
        {
            test.Time.Advance(TimeSpan.FromSeconds(seconds));
            await test.FailAsync();
            await Assert.That(test.Cli.Asked.Count).IsEqualTo(asked);
        }

        await Assert.That(await test.Credential.TryAgainAsync()).IsEqualTo(new AzureCliProblem.NotInstalled());
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(5);

        test.Cli.Answer = test.NextToken;
        await Assert.That(await test.Credential.TryAgainAsync()).IsNull();
        await Assert.That(await test.GetAsync()).IsEqualTo("token-1");
        await Assert.That(test.Problems).IsEqualTo(2);
    }

    [Test]
    public async Task A_refused_token_the_organisation_still_takes_is_kept_and_not_looked_at_again_at_once()
    {
        using var test = new Setup();
        var sent = await test.Credential.GetAuthorizationAsync(default);

        await Assert.That(test.Credential.Refused(sent)).IsTrue();
        await Assert.That(await test.GetAsync()).IsEqualTo("token-1");
        await Assert.That(test.Credential.Refused(sent)).IsFalse();

        await Assert.That(test.Cli.Asked.Count).IsEqualTo(1);
        await Assert.That(test.Checked.Count).IsEqualTo(2);
        await Assert.That(test.Problems).IsEqualTo(0);
    }

    [Test]
    public async Task A_refused_token_that_is_no_longer_good_is_replaced_once_for_all()
    {
        using var test = new Setup();
        var sent = await test.Credential.GetAuthorizationAsync(default);
        test.Refused.Add("token-1");

        await Assert.That(test.Credential.Refused(sent)).IsTrue();
        await Assert.That(test.Credential.Refused(sent)).IsTrue();

        await Assert.That(await test.GetAsync()).IsEqualTo("token-2");
        await Assert.That(test.Credential.Refused(sent)).IsTrue();
        await Assert.That(await test.GetAsync()).IsEqualTo("token-2");
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_refused_token_handed_out_again_has_expired_and_is_no_loop()
    {
        using var test = new Setup();
        var sent = await test.Credential.GetAuthorizationAsync(default);
        test.Refused.Add("token-1");
        test.Cli.Answer = () => new AzureCliToken("token-1", test.Time.GetUtcNow().AddHours(1));

        test.Credential.Refused(sent);
        for (var i = 0; i < 5; i++)
        {
            await test.FailAsync();
        }

        await Assert.That(test.Credential.Problem).IsEqualTo(new AzureCliProblem.Expired(_tenant));
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_new_token_that_is_refused_after_it_worked_has_not_expired()
    {
        using var test = new Setup();
        var sent = await test.Credential.GetAuthorizationAsync(default);
        test.Refused.Add("token-1");
        test.Refused.Add("token-2");

        test.Credential.Refused(sent);
        var failure = await test.FailAsync();

        await Assert.That(test.Credential.Problem).IsEqualTo(new AzureCliProblem.NoLongerLetIn("sample-org"));
        await Assert.That(AzureCliProblem.IsIn(failure.Message)).IsTrue();
        await Assert.That(failure.Message).Contains("An access token may still work.");
    }

    [Test]
    public async Task A_first_token_that_is_refused_is_not_let_in()
    {
        using var test = new Setup();
        test.Refused.Add("token-1");

        await Assert.That(await test.Credential.TryAgainAsync()).IsEqualTo(new AzureCliProblem.NotLetIn("sample-org"));
        await Assert.That((await test.FailAsync()).Kind).IsEqualTo(AdoErrorKind.SignInRequired);
    }

    [Test]
    public async Task A_token_of_another_person_is_never_handed_out()
    {
        using var test = new Setup(person: Guid.NewGuid());

        await Assert.That(await test.Credential.TryAgainAsync()).IsEqualTo(new AzureCliProblem.AnotherPerson("sample-org", _tenant));
        await test.FailAsync();
    }

    [Test]
    public async Task Somebody_else_signing_in_later_is_noticed_at_the_next_token()
    {
        using var test = new Setup();
        await test.GetAsync();
        test.Person = Guid.NewGuid();
        test.Time.Advance(TimeSpan.FromHours(2));

        await test.FailAsync();

        await Assert.That(test.Credential.Problem).IsTypeOf<AzureCliProblem.AnotherPerson>();
    }

    [Test]
    public async Task Without_a_network_nothing_is_said_against_the_sign_in()
    {
        using var test = new Setup();
        test.Unreachable = true;

        var error = await test.FailAsync();

        await Assert.That(error.Kind).IsEqualTo(AdoErrorKind.Network);
        await Assert.That(error.Message).DoesNotContain("az login");
    }

    [Test]
    public async Task Without_a_network_the_pause_stays_short_and_the_token_is_kept_to_be_checked_again()
    {
        using var test = new Setup();
        test.Unreachable = true;
        await test.FailAsync();
        for (var i = 2; i <= 8; i++)
        {
            await test.FailAsync();
            test.Time.Advance(TimeSpan.FromSeconds(11));
            await test.FailAsync();
            await Assert.That(test.Checked.Count).IsEqualTo(i);
        }

        await Assert.That(test.Cli.Asked.Count).IsEqualTo(1);
        await Assert.That(test.Credential.IsIn("it says token-1")).IsTrue();
        test.Unreachable = false;
        test.Time.Advance(TimeSpan.FromSeconds(11));

        await Assert.That(await test.GetAsync()).IsEqualTo("token-1");
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_kept_token_that_is_refused_makes_place_for_a_new_one()
    {
        using var test = new Setup();
        test.Unreachable = true;
        await test.FailAsync();
        test.Unreachable = false;
        test.Refused.Add("token-1");
        test.Time.Advance(TimeSpan.FromSeconds(11));

        await Assert.That(await test.GetAsync()).IsEqualTo("token-2");
    }

    [Test]
    public async Task The_azure_cli_without_a_network_is_asked_again_after_the_same_short_pause()
    {
        using var test = new Setup();
        test.Cli.Answer = () => new AzureCliProblem.NotAsked(AdoErrorKind.Network);
        for (var i = 1; i <= 8; i++)
        {
            await test.FailAsync();
            await test.FailAsync();
            await Assert.That(test.Cli.Asked.Count).IsEqualTo(i);
            test.Time.Advance(TimeSpan.FromSeconds(11));
        }
    }

    [Test]
    public async Task A_press_asks_at_once_but_presses_in_a_row_ask_once()
    {
        using var test = new Setup();
        test.Cli.Answer = () => new AzureCliProblem.NotSignedIn(null);
        await test.FailAsync();
        for (var i = 0; i < 5; i++)
        {
            test.Credential.PersonAsks();
            await test.FailAsync();
        }

        await Assert.That(test.Cli.Asked.Count).IsEqualTo(2);
        test.Time.Advance(TimeSpan.FromSeconds(6));
        await test.FailAsync();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(2);

        test.Cli.Answer = test.NextToken;
        test.Credential.PersonAsks();
        await Assert.That(await test.GetAsync()).IsEqualTo("token-1");
        test.Time.Advance(TimeSpan.FromSeconds(6));
        test.Credential.PersonAsks();
        await test.GetAsync();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(3);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_token_refused_while_it_is_being_renewed_is_checked_before_it_is_dropped(bool isRevoked)
    {
        using var test = new Setup();
        var sent = await test.Credential.GetAuthorizationAsync(default);
        test.Time.Advance(TimeSpan.FromMinutes(57));
        var hold = new TaskCompletionSource();
        test.Cli.Until = hold.Task;
        test.Cli.Answer = () => new AzureCliProblem.TookTooLong();
        await test.GetAsync();
        if (isRevoked)
        {
            test.Refused.Add("token-1");
        }

        await Assert.That(test.Credential.Refused(sent)).IsTrue();
        var next = isRevoked ? null : test.GetAsync();
        var failing = isRevoked ? test.FailAsync() : null;
        hold.SetResult();

        await Assert.That(next is null ? null : await next).IsEqualTo(isRevoked ? null : "token-1");
        await Assert.That(failing is null ? null : (await failing).Message).IsEqualTo(isRevoked ? new AzureCliProblem.TookTooLong().Text : null);
        await Assert.That(test.Checked).IsEquivalentTo(["token-1", "token-1"]);
        await Assert.That(test.Problems).IsEqualTo(isRevoked ? 1 : 0);
    }

    [Test]
    public async Task Separate_refusals_do_not_add_up_and_a_new_token_starts_from_the_beginning()
    {
        using var test = new Setup();
        var sent = await test.Credential.GetAuthorizationAsync(default);

        // Each on its own, minutes apart: looked at every time.
        for (var i = 0; i < 6; i++)
        {
            await Assert.That(test.Credential.Refused(sent)).IsTrue();
            await test.GetAsync();
            test.Time.Advance(TimeSpan.FromMinutes(6));
        }

        // One after the other: less and less often.
        var looked = test.Checked.Count;
        for (var i = 0; i < 30; i++)
        {
            test.Credential.Refused(sent);
            await test.GetAsync();
            test.Time.Advance(TimeSpan.FromSeconds(20));
        }

        await Assert.That(test.Checked.Count - looked).IsLessThan(6);

        test.Time.Advance(TimeSpan.FromMinutes(20));
        sent = await test.Credential.GetAuthorizationAsync(default);
        await Assert.That(sent.Parameter).IsEqualTo("token-2");
        test.Refused.Add("token-2");
        await Assert.That(test.Credential.Refused(sent)).IsTrue();
        await Assert.That(await test.GetAsync()).IsEqualTo("token-3");
        test.Refused.Add("token-3");
        await Assert.That(test.Credential.Refused(new AuthenticationHeaderValue("Bearer", "token-3"))).IsTrue();
        await Assert.That(await test.GetAsync()).IsEqualTo("token-4");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_question_begun_before_the_press_does_not_answer_it(bool isF5)
    {
        using var test = new Setup();
        var hold = new TaskCompletionSource();
        test.Cli.Until = hold.Task;
        var answers = new Queue<AzureCliAnswer>([new AzureCliProblem.NotSignedIn(null), test.NextToken()]);
        test.Cli.Answer = answers.Dequeue;
        var before = test.GetAsync();
        await Wait.UntilAsync(() => test.Cli.Asked.Count == 1);

        if (isF5)
        {
            test.Credential.PersonAsks();
        }

        var trying = isF5 ? null : test.Credential.TryAgainAsync();
        hold.SetResult();

        await Assert.That(await before).IsEqualTo("token-1");
        await Assert.That(trying is null ? null : await trying).IsNull();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(2);
        await Assert.That(test.Problems).IsEqualTo(0);
    }

    [Test]
    public async Task An_address_without_an_organisation_is_told_as_that()
    {
        using var test = new Setup();
        test.IsMissing = true;

        var error = await test.FailAsync();

        await Assert.That(error.Kind).IsEqualTo(AdoErrorKind.NotFound);
        await Assert.That(error.Message).IsEqualTo("Azure DevOps has no organisation at this address that your account can see. It may have been renamed or removed, or your account has lost its access.");
    }

    [Test]
    public async Task A_token_that_has_already_ended_is_not_understood()
    {
        using var test = new Setup();
        test.Cli.Answer = () => new AzureCliToken("token-1", test.Time.GetUtcNow());

        await Assert.That(await test.Credential.TryAgainAsync()).IsEqualTo(new AzureCliProblem.NotUnderstood());
        await Assert.That(test.Checked).IsEmpty();
    }

    [Test]
    public async Task The_token_is_in_no_text_and_masked_where_an_answer_repeats_it()
    {
        using var test = new Setup();
        await test.GetAsync();
        test.Time.Advance(TimeSpan.FromHours(1));
        await test.GetAsync();

        await Assert.That(test.Credential.Redact("a token-1 b token-2 c")).IsEqualTo("a *** b *** c");
        await Assert.That(test.Credential.IsIn("x token-2")).IsTrue();
        await Assert.That(test.Credential.IsIn("x")).IsFalse();
        await Assert.That(test.Credential.ToString()).IsEqualTo("AzureCliCredential(***)");

        test.Cli.Answer = () => throw new InvalidOperationException("token-3 and its words");
        test.Time.Advance(TimeSpan.FromHours(1));
        await Assert.That((await test.FailAsync()).ToString()).DoesNotContain("token-");
        await Assert.That(test.Log.ToString()).DoesNotContain("token-").And.Contains("InvalidOperationException");
        await Assert.That(test.Log.Lines[0]).IsEqualTo("Info connection: Azure CLI sign-in: a new token, 0 ms.");
    }

    [Test]
    public async Task When_the_connection_ends_the_question_is_ended_and_the_token_forgotten()
    {
        var test = new Setup();
        await test.GetAsync();
        test.Time.Advance(TimeSpan.FromHours(1));
        test.Cli.Until = new TaskCompletionSource().Task;
        var waiting = test.FailAsync();
        await Wait.UntilAsync(() => test.Cli.Asked.Count == 2);

        test.Credential.Dispose();
        test.Credential.Dispose();

        await waiting;
        await Assert.That(test.Cli.Ended).IsEqualTo(1);
        await Assert.That(test.Credential.Redact("an answer still under way with token-1")).IsEqualTo("***");
        await Assert.That(test.Credential.IsIn("token-1")).IsFalse();
        await Assert.That(test.Credential.Refused(new AuthenticationHeaderValue("Bearer", "token-1"))).IsFalse();
        await test.FailAsync();
        await Assert.That(test.Cli.Asked.Count).IsEqualTo(2);
    }

    // A credential over an invented Azure CLI that gives token-1, token-2 and so on, each good for an hour.
    private sealed class Setup : IDisposable
    {
        private int _given;

        public Setup(Guid? person = null)
        {
            Cli = new FakeAzureCli(NextToken);
            Credential = new AzureCliCredential(Cli, AdoOrganization.Parse("https://dev.azure.com/sample-org"), _tenant, person, WhoAmIAsync, Time, Log);
            Credential.ProblemChanged += (_, _) => Problems++;
        }

        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

        public MemoryLog Log { get; } = new();

        public FakeAzureCli Cli { get; }

        public AzureCliCredential Credential { get; }

        // The tokens the organisation was shown, and those it does not take.
        public List<string> Checked { get; } = [];

        public HashSet<string> Refused { get; } = [];

        public Guid Person { get; set; } = _me;

        public bool Unreachable { get; set; }

        public bool IsMissing { get; set; }

        public int Problems { get; private set; }

        public AzureCliAnswer NextToken() => new AzureCliToken($"token-{++_given}", Time.GetUtcNow().AddHours(1));

        public async Task<string> GetAsync() => (await Credential.GetAuthorizationAsync(default)).Parameter!;

        public async Task<AdoSignInException> FailAsync() => (await Assert.That(GetAsync).Throws<AdoSignInException>())!;

        public void Dispose() => Credential.Dispose();

        private async Task<Guid> WhoAmIAsync(IAdoCredential credential, CancellationToken cancellationToken)
        {
            var token = (await credential.GetAuthorizationAsync(cancellationToken)).Parameter!;
            Checked.Add(token);
            return Unreachable ? throw new AdoApiException(AdoErrorKind.Network, "No network.")
                : IsMissing ? throw new AdoApiException(AdoErrorKind.NotFound, "None.")
                : Refused.Contains(token) ? throw new AdoApiException(AdoErrorKind.Unauthorized, "No.")
                : Person;
        }
    }
}
