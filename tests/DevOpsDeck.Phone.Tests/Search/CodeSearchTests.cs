using System.Net;
using DevOpsDeck.Phone.Search;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Search;

/// <summary>The search's Code tab.</summary>
public sealed class CodeSearchTests
{
    private const string Code = "POST /fabrikam-sample/Sample Project/_apis/search/codesearchresults";
    private const string WorkItems = "POST /fabrikam-sample/Sample Project/_apis/search/workitemsearchresults";
    private static readonly Guid _orders = Guid.Parse("5a3c1e00-0000-4000-8000-000000000501");
    private readonly WatchedPhone _watched = new();

    [Test]
    public async Task Code_is_asked_for_only_in_its_tab_and_only_when_the_person_asks()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Search();
        page.Type("IsValid");
        await page.AskAsync();
        await Assert.That(_watched.Asked).IsEquivalentTo([WorkItems]);

        page.Show(SearchTab.Code);
        await Assert.That(_watched.Asked.Count).IsEqualTo(1);
        await Assert.That(page.FoundCode.Value).IsNull();
        await page.AskAsync();
        await Assert.That(_watched.Asked).IsEquivalentTo([WorkItems, Code]);

        // What each tab found stays while the text does.
        page.Show(SearchTab.WorkItems);
        await Assert.That(page.Found.Value).IsNotNull();
        await Assert.That(page.FoundCode.Value!.Total).IsEqualTo(3);
        page.Type("IsVali");
        await Assert.That(page.Found.Value).IsNull();
        await Assert.That(page.FoundCode.Value).IsNull();
        await Assert.That(_watched.Asked.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_hit_says_where_it_is_and_opens_there()
    {
        using var phone = _watched.Open();
        var page = await AskAsync(phone, "IsValid");
        var hits = page.FoundCode.Value!.Files;
        await Assert.That(hits.Select(h => h.Where)).IsEquivalentTo(
            ["orders-api, src/Orders.Api/Validation, on main", "orders-api, src/Orders.Api/Validation, on release/2.8", "billing-web, src/app/invoices"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(hits[0].Line).IsEqualTo("8");
        await Assert.That(hits[0].Code).StartsWith("public bool IsValid(");
        await Assert.That(hits[0].Words.Single()).IsEqualTo(new DevOpsDeck.App.Shared.Design.Diff.CharRange(12, 7));

        // With only what is documented: no line on the row, and the file works it out.
        await Assert.That(hits[1].Line).IsNull();
        await Assert.That(hits[1].Code).IsNull();
        _watched.Clear();
        var file = phone.Session.CodeFile((CodeFileScreen)hits[1].Opens!);
        await file.OpenAsync();
        await phone.Session.Code.Saving;
        await Assert.That(file.Find.Count).IsEqualTo("3 of 3");

        // The answer named the repository: no other request for it.
        await Assert.That(_watched.Asked.Count).IsEqualTo(1);
        await Assert.That(file.Address).IsNotNull();
        await Assert.That(hits[2].Opens).IsEqualTo(new CodeFileScreen(CodeRepository(2), "main", "/src/app/invoices/invoice-table.ts"));
    }

    /// <summary>Once the default branch is known, only another one is named.</summary>
    [Test]
    public async Task A_hit_on_another_branch_than_the_default_one_says_so()
    {
        using var phone = _watched.Open();
        await phone.Session.Code.OpenAsync();
        var hits = (await AskAsync(phone, "IsValid")).FoundCode.Value!.Files;
        await Assert.That(hits.Select(h => h.Where)).IsEquivalentTo(
            ["orders-api, src/Orders.Api/Validation", "orders-api, src/Orders.Api/Validation, on release/2.8", "billing-web, src/app/invoices"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(((CodeFileScreen)hits[1].Opens!).Branch).IsEqualTo("release/2.8");
    }

    [Test]
    public async Task A_pasted_address_goes_straight_in_both_tabs_and_a_number_in_one()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Search();
        page.Show(SearchTab.Code);
        page.Type("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4120");
        await Assert.That(page.Straight.Count + page.OnThisPhone.Count).IsEqualTo(1);
        await Assert.That(page.Enter()).IsEqualTo(new WorkItemScreen(4120));
        page.Type("4120");
        await Assert.That(page.Straight).IsEmpty();
        page.Show(SearchTab.WorkItems);
        await Assert.That(page.Straight).IsNotEmpty();
    }

    /// <summary>The answer without ids: by its name when the repositories are read, else in the browser.</summary>
    [Test]
    public async Task A_hit_without_an_id_opens_by_its_name_or_in_the_browser()
    {
        using var phone = _watched.Open();
        var hits = (await AskAsync(phone, "invoice")).FoundCode.Value!.Files;
        await Assert.That(hits.All(h => h.Opens is null && h.Web is not null)).IsTrue();
        await phone.Session.Code.OpenAsync();
        hits = (await AskAsync(phone, "invoice")).FoundCode.Value!.Files;
        await Assert.That(hits[0].Opens).IsEqualTo(new CodeFileScreen(_orders, "main", "/src/Orders.Api/Export/InvoiceExporter.cs"));
    }

    [Test]
    [Arguments(HttpStatusCode.NotFound, "it may need the Code Search extension")]
    [Arguments(HttpStatusCode.Unauthorized, "or it has expired")]
    [Arguments(HttpStatusCode.Forbidden, "Code: Read")]
    public async Task A_refusal_says_which_it_can_be_and_touches_nothing_else(HttpStatusCode status, string words)
    {
        using var phone = _watched.Open(path => path.EndsWith("codesearchresults", StringComparison.Ordinal) ? new(status) : null);
        var page = await AskAsync(phone, "IsValid");
        await Assert.That(page.FoundCode.Trouble!.Text).Contains(words);
        await Assert.That(page.FoundCode.Trouble.Kind).IsNotEqualTo(TroubleKind.TokenRefused);
        page.Show(SearchTab.WorkItems);
        await page.AskAsync();
        await Assert.That(page.Found.Trouble).IsNull();
        await phone.Session.Code.OpenAsync();
        await Assert.That(phone.Session.Code.Trouble).IsNull();
    }

    [Test]
    [Arguments("""{"count":1,"results":[{"fileName":"a.cs","path":"/a.cs","repository":{"name":"orders-api","type":"git"},"matches":{"content":"?"}}]}""")]
    [Arguments("""{"count":1,"results":[{"fileName":"a.cs","path":"/a.cs","repository":{"name":"orders-api","type":"git"},"matches":[]}]}""")]
    [Arguments("""{"count":1,"results":[{"path":"/a.cs","repository":{"name":"orders-api","type":"git"},"matches":{"content":[{"charOffset":-1,"length":1},{"charOffset":"x"},7]}}]}""")]
    public async Task Places_of_another_shape_are_left_out(string answer)
    {
        using var phone = _watched.Open(path => path.EndsWith("codesearchresults", StringComparison.Ordinal)
            ? new(HttpStatusCode.OK) { Content = new StringContent(answer, System.Text.Encoding.UTF8, "application/json") } : null);
        var page = await AskAsync(phone, "IsValid");
        await Assert.That(page.FoundCode.Trouble).IsNull();
        await Assert.That(page.FoundCode.Value!.Files.Single().Name).IsEqualTo("a.cs");
        await Assert.That(page.FoundCode.Value.Files[0].Line).IsNull();
    }

    [Test]
    public async Task A_number_is_looked_for_in_code()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Search();
        page.Type("4120");
        await Assert.That(page.Enter()).IsEqualTo(new WorkItemScreen(4120));
        page.Show(SearchTab.Code);
        await Assert.That(page.Enter()).IsNull();
        await page.AskAsync();
        await Assert.That(page.FoundCode.Value!.Words).StartsWith("No code found.");
    }

    private static Guid CodeRepository(int n) => Guid.Parse($"5a3c1e00-0000-4000-8000-00000000050{n}");

    private static async Task<SearchPage> AskAsync(InventedPhone phone, string text)
    {
        var page = phone.Session.Search();
        page.Show(SearchTab.Code);
        page.Type(string.Empty);
        page.Type(text);
        await page.AskAsync();
        return page;
    }
}
