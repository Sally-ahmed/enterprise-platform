using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ApprovalsService;
using ClosedXML.Excel;
using Platform.Clients;
using SamplePortal.Api.PurchaseRequests;
using static Platform.Tests.TestUsers;

namespace Platform.Tests;

[Collection("platform")]
public class PortalTests(TestPlatform p)
{
    private const string Url = "/api/purchase-requests";
    private static string New(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];
    private static RequestInput Input(params Guid[] files) => new("أجهزة لابتوب", "IT", 12500.50m, "Replacement laptops", files);

    private static async Task<int> CreateAsync(HttpClient c, RequestInput input)
    {
        var res = await c.PostAsJsonAsync(Url, input);
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private async Task<Guid> UploadAsync(DevToken who)
    {
        var res = await p.Files.As(who).UploadAsync("quote.pdf", Encoding.ASCII.GetBytes("%PDF-1.7 quote"));
        return Guid.Parse(res.Headers.Location!.ToString().Split('/')[^1]);
    }

    [Fact]
    public async Task Full_journey_from_draft_to_approved()
    {
        var who = User(New("sara"));
        var c = p.Portal.As(who);
        var file = await UploadAsync(who);
        var id = await CreateAsync(c, Input(file));
        (await c.PostAsJsonAsync($"{Url}/{id}/submit", new SubmitInput(1))).EnsureSuccessStatusCode();

        // The outbox delivers to the approvals service in the background.
        var detail = await EventuallyAsync(() => c.JsonAsync($"{Url}/{id}"), d => d.GetProperty("approval").ValueKind == JsonValueKind.Object);
        var approval = detail.GetProperty("approvalId").GetGuid();
        await DecideAsync("Approver.Manager", approval, 1);
        await DecideAsync("Approver.Finance", approval, 2);
        await EventuallyAsync(() => c.JsonAsync($"{Url}/{id}"), d => d.GetProperty("request").GetProperty("status").GetString() == "Approved");

        await EventuallyAsync(() => p.Notifications.As(who).JsonAsync("/api/notifications/mine"),
            n => n.GetProperty("total").GetInt32() == 1 && n.GetProperty("items")[0].GetProperty("titleEn").GetString()!.StartsWith("Approved"));
        await EventuallyAsync(() => p.Audit.As(User("aud", "Platform.Auditor")).JsonAsync($"/api/audit-events?actorId={who.Id}"),
            a => a.GetProperty("total").GetInt32() == 1);
        Assert.Equal("%PDF-1.7 quote", await c.GetStringAsync($"{Url}/{id}/attachments/{file}"));
        Assert.Equal(HttpStatusCode.NotFound, (await p.Portal.As(User("nosy")).GetAsync($"{Url}/{id}/attachments/{file}")).StatusCode);
    }

    private async Task DecideAsync(string role, Guid id, int version) =>
        (await p.Approvals.As(User(New("app"), role)).SendAsync($"/api/requests/{id}/decision", new DecisionInput(ApprovalDecision.Approve, null, version))).EnsureSuccessStatusCode();

    [Fact]
    public async Task People_see_only_their_own_requests_unless_they_are_readers()
    {
        var (a, b) = (p.Portal.As(User(New("a"))), p.Portal.As(User(New("b"))));
        var id = await CreateAsync(a, Input());
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"{Url}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PutAsJsonAsync($"{Url}/{id}", Input() with { Version = 1 })).StatusCode);
        Assert.Equal(0, (await b.JsonAsync(Url)).GetProperty("total").GetInt32());
        var reader = p.Portal.As(User("r", PurchaseRequestService.ReaderRole));
        Assert.False((await reader.JsonAsync($"{Url}/{id}")).GetProperty("canEdit").GetBoolean());
    }

    [Fact]
    public async Task Cannot_attach_someone_elses_file()
    {
        var file = await UploadAsync(User("victim"));
        var res = await p.Portal.As(User("thief")).PostAsJsonAsync(Url, Input(file));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("bad_attachment", await res.CodeAsync());
    }

    [Fact]
    public async Task Edits_are_checked()
    {
        var c = p.Portal.As(User(New("e")));
        var id = await CreateAsync(c, Input());
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"{Url}/{id}", Input() with { Title = "New", Version = 1 })).StatusCode);
        Assert.Equal("changed_elsewhere", await (await c.PutAsJsonAsync($"{Url}/{id}", Input() with { Version = 1 })).CodeAsync());
        (await c.PostAsJsonAsync($"{Url}/{id}/submit", new SubmitInput(2))).EnsureSuccessStatusCode();
        Assert.Equal("not_editable", await (await c.PutAsJsonAsync($"{Url}/{id}", Input() with { Version = 3 })).CodeAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(Url, Input() with { Title = "", Amount = 0 })).StatusCode);
    }

    [Fact]
    public async Task List_searches_sorts_and_pages_and_summary_adds_up()
    {
        var c = p.Portal.As(User(New("l")));
        foreach (var amount in new[] { 300m, 100.25m, 200m }) await CreateAsync(c, Input() with { Title = $"Item {amount}", Amount = amount });
        var page = await c.JsonAsync($"{Url}?sort=amount&desc=false&page=1&pageSize=2&search=ITEM&status=Draft");
        Assert.Equal(3, page.GetProperty("total").GetInt32());
        Assert.Equal([100.25m, 200m], page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("amount").GetDecimal()));
        var summary = await c.JsonAsync($"{Url}/summary");
        Assert.Equal(600.25m, summary.GetProperty("byStatus")[0].GetProperty("amount").GetDecimal());
        Assert.Equal("IT", summary.GetProperty("byDepartment")[0].GetProperty("department").GetString());
    }

    [Fact]
    public async Task List_filters_by_department_dates_and_amount()
    {
        var c = p.Portal.As(User(New("f")));
        await CreateAsync(c, Input() with { Department = "HR", Amount = 50 });
        await CreateAsync(c, Input() with { Department = "IT", Amount = 500 });
        async Task<int> CountAsync(string query) => (await c.JsonAsync($"{Url}?{query}")).GetProperty("total").GetInt32();
        var (before, after) = (DateTime.UtcNow.AddHours(-1).ToString("O"), DateTime.UtcNow.AddHours(1).ToString("O"));

        Assert.Equal(1, await CountAsync("department=HR"));
        Assert.Equal(1, await CountAsync("minAmount=50.01"));
        Assert.Equal(1, await CountAsync("maxAmount=50"));
        Assert.Equal(2, await CountAsync($"from={before}&to={after}"));
        Assert.Equal(0, await CountAsync($"from={after}"));
        Assert.Equal(0, await CountAsync($"to={before}"));
    }

    [Fact]
    public async Task Arabic_export_is_right_to_left_and_never_runs_formulas()
    {
        var c = p.Portal.As(User(New("x")));
        await CreateAsync(c, Input() with { Title = "=1+1" });
        using var book = new XLWorkbook(await c.GetStreamAsync($"{Url}/export?lang=ar"));
        var sheet = book.Worksheet(1);
        Assert.True(sheet.RightToLeft);
        Assert.Equal("الرقم", sheet.Cell(1, 1).GetString());
        Assert.False(sheet.Cell(2, 2).HasFormula);
        Assert.Equal("=1+1", sheet.Cell(2, 2).GetString());
    }

    [Fact]
    public async Task Web_config_is_public_and_unknown_api_paths_are_not_the_web_page()
    {
        var anonymous = p.Portal.CreateClient();
        Assert.Equal("dev", (await anonymous.JsonAsync("/config.json")).GetProperty("authMode").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await p.Portal.As(User("u")).GetAsync("/api/nope")).StatusCode);
    }
}
