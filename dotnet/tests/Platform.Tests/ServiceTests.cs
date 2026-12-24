using System.Net;
using System.Text;
using NotificationsService;
using ApprovalsService;
using AuditService;
using FilesService;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Clients;
using static Platform.Tests.TestUsers;

namespace Platform.Tests;

[Collection("platform")]
public class ServiceTests(TestPlatform p)
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7 test");
    private static string New(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    // ---- access ----
    [Fact]
    public async Task Anonymous_calls_are_refused_but_health_is_open()
    {
        var c = p.Audit.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/audit-events")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task A_person_cannot_use_service_endpoints_even_with_the_service_role()
    {
        var c = p.Audit.As(User("mallory", "Platform.Service"));
        var res = await c.SendAsync("/api/audit-events", Event(Guid.NewGuid(), "x"));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    // ---- audit ----
    [Fact]
    public async Task Audit_records_the_calling_application_once_and_only_auditors_read_it()
    {
        var entity = New("e");
        var id = Guid.NewGuid();
        var app = p.Audit.As(App("portal-a"));
        var e = Event(id, entity) with { Application = "forged" };
        Assert.Equal(HttpStatusCode.Created, (await app.SendAsync("/api/audit-events", e)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.SendAsync("/api/audit-events", e)).StatusCode);

        var page = await p.Audit.As(User("aud", "Platform.Auditor")).JsonAsync($"/api/audit-events?entityId={entity}&from=2020-01-01T00:00:00Z");
        Assert.Equal(1, page.GetProperty("total").GetInt32());
        Assert.Equal("portal-a", page.GetProperty("items")[0].GetProperty("application").GetString());
        Assert.Contains("تفاصيل", page.GetProperty("items")[0].GetProperty("details").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Audit.As(User("bob")).GetAsync("/api/audit-events")).StatusCode);
    }

    private static AuditEventDto Event(Guid id, string entity) =>
        new(id, DateTime.UtcNow, "u1", "User", "test", "Thing", entity, "تفاصيل", null);

    [Fact]
    public async Task Long_text_is_stored_whole()
    {
        var entity = New("long");
        var text = new string('ض', 50_000);
        (await p.Audit.As(App("portal-a")).SendAsync("/api/audit-events", Event(Guid.NewGuid(), entity) with { Details = text })).EnsureSuccessStatusCode();
        var page = await p.Audit.As(User("aud", "Platform.Auditor")).JsonAsync($"/api/audit-events?entityId={entity}");
        Assert.Equal(text, page.GetProperty("items")[0].GetProperty("details").GetString());
    }

    // ---- files ----
    [Fact]
    public async Task File_is_private_to_its_owner_then_to_the_portal_that_linked_it()
    {
        var owner = p.Files.As(User("owner"));
        var res = await owner.UploadAsync("عقد.pdf", Pdf);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var id = res.Headers.Location!.ToString().Split('/')[^1];

        Assert.Equal(HttpStatusCode.NotFound, (await p.Files.As(User("other")).GetAsync($"/api/files/{id}/content")).StatusCode);
        var portal = p.Files.As(App("portal-a"));
        Assert.Equal(HttpStatusCode.NotFound, (await portal.GetAsync($"/api/files/{id}/content")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await portal.SendAsync($"/api/files/{id}/link", new LinkFile("someone-else", "r1"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await portal.SendAsync($"/api/files/{id}/link", new LinkFile("owner", "r1"))).StatusCode);
        Assert.Equal(Pdf, await portal.GetByteArrayAsync($"/api/files/{id}/content"));

        var otherPortal = p.Files.As(App("portal-b"));
        Assert.Equal(HttpStatusCode.NotFound, (await otherPortal.GetAsync($"/api/files/{id}/content")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await otherPortal.SendAsync($"/api/files/{id}/link", new LinkFile("owner", "r2"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"/api/files/{id}")).StatusCode);
    }

    [Theory]
    [InlineData("tool.exe", "MZ")]
    [InlineData("renamed.pdf", "MZ not a pdf")]
    [InlineData("noextension", "%PDF-")]
    public async Task Disallowed_or_disguised_files_are_refused(string name, string content)
    {
        var res = await p.Files.As(User("owner")).UploadAsync(name, Encoding.ASCII.GetBytes(content));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("file_type", await res.CodeAsync());
    }

    // ---- notifications ----
    [Fact]
    public async Task Notifications_reach_the_role_and_read_state_is_per_person()
    {
        var role = New("role");
        var app = p.Notifications.As(App("portal-a"));
        var n = new SendNotification(Guid.NewGuid(), "approval.assigned", null, role, null,
            new() { ["title"] = "شراء", ["requester"] = "Sara", ["reference"] = "PR-1" }, "/requests/1");
        Assert.Equal(HttpStatusCode.Created, (await app.SendAsync("/api/notifications", n)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.SendAsync("/api/notifications", n)).StatusCode);

        var (a, b) = (p.Notifications.As(User(New("a"), role)), p.Notifications.As(User(New("b"), role)));
        var mine = await a.JsonAsync("/api/notifications/mine");
        Assert.Equal(1, mine.GetProperty("total").GetInt32());
        Assert.Equal("مطلوب اعتماد: شراء", mine.GetProperty("items")[0].GetProperty("titleAr").GetString());
        (await a.SendAsync("/api/notifications/mine/read", new[] { n.Id })).EnsureSuccessStatusCode();
        Assert.Equal(0, (await a.JsonAsync("/api/notifications/mine/unread-count")).GetProperty("count").GetInt32());
        Assert.Equal(1, (await b.JsonAsync("/api/notifications/mine/unread-count")).GetProperty("count").GetInt32());
        Assert.Equal(0, (await p.Notifications.As(User("c")).JsonAsync("/api/notifications/mine")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Admin_can_override_a_template()
    {
        var key = New("tpl");
        var admin = p.Notifications.As(User("root", "Platform.Admin"));
        using var body = System.Net.Http.Json.JsonContent.Create(new TemplateInput("Hi {{name}}", "مرحبا {{name}}", "b", "ب"));
        (await admin.PutAsync($"/api/templates/{key}", body)).EnsureSuccessStatusCode();
        var user = New("u");
        (await p.Notifications.As(App("a")).SendAsync("/api/notifications", new SendNotification(Guid.NewGuid(), key, user, null, null, new() { ["name"] = "Ali" }, null))).EnsureSuccessStatusCode();
        var mine = await p.Notifications.As(User(user)).JsonAsync("/api/notifications/mine");
        Assert.Equal("Hi Ali", mine.GetProperty("items")[0].GetProperty("titleEn").GetString());
    }

    [Theory]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("//evil.test", false)]
    [InlineData("/\\evil.test", false)]
    [InlineData("/requests/1", true)]
    [InlineData("https://portal.test/x", true)]
    public void Only_web_links_are_accepted(string link, bool ok) => Assert.Equal(ok, Links.IsSafe(link));

    [Fact]
    public void Email_has_both_languages_and_encodes_data()
    {
        var m = EmailWorker.Compose(new Notification
        {
            TitleEn = "Approved: <b>x</b>\r\nBcc: a@b.test", TitleAr = "تم", BodyEn = "ok", BodyAr = "نعم", Email = "u@example.test", Link = "/requests/1",
        }, "portal@example.test", "https://portal.test/");
        Assert.DoesNotContain("\n", m.Subject);
        Assert.Empty(m.Bcc);
        Assert.DoesNotContain("<b>x</b>", m.HtmlBody);
        Assert.Contains("dir=\"rtl\"", m.HtmlBody);
        Assert.Contains("https://portal.test/requests/1", m.HtmlBody);
    }

    // ---- approvals ----
    private async Task<(Guid Id, string Manager, string Finance)> SubmitAsync(string requester = "req")
    {
        var (manager, finance, key) = (New("mgr"), New("fin"), New("def"));
        using var definition = System.Net.Http.Json.JsonContent.Create(new DefinitionInput([
            new() { NameEn = "Manager", NameAr = "المدير", Assignee = "manager" },
            new() { NameEn = "Finance", NameAr = "المالية", Role = finance }]));
        (await p.Approvals.As(User("root", "Platform.Admin")).PutAsync($"/api/definitions/{key}", definition)).EnsureSuccessStatusCode();
        var s = new SubmitApproval(Guid.NewGuid(), key, "R-1", "طلب", new(requester, "Req", null), "/r/1",
            new() { ["manager"] = new(manager, "Mgr", null) });
        var app = p.Approvals.As(App("portal-a"));
        Assert.Equal(HttpStatusCode.Created, (await app.SendAsync("/api/requests", s)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.SendAsync("/api/requests", s)).StatusCode);
        return (s.Id, manager, finance);
    }

    [Fact]
    public async Task Over_long_input_is_refused_before_it_reaches_the_database()
    {
        var s = new SubmitApproval(Guid.NewGuid(), "k", "R-1", new string('x', 301), new("u", "U", null), null);
        Assert.Equal(HttpStatusCode.BadRequest, (await p.Approvals.As(App("portal-a")).SendAsync("/api/requests", s)).StatusCode);
    }

    private static Task<HttpResponseMessage> Decide(HttpClient c, Guid id, ApprovalDecision d, int version, string? comment = null) =>
        c.SendAsync($"/api/requests/{id}/decision", new DecisionInput(d, comment, version));

    [Fact]
    public async Task Request_moves_through_both_steps()
    {
        var (id, manager, financeRole) = await SubmitAsync();
        var (m, f) = (p.Approvals.As(User(manager)), p.Approvals.As(User(New("f"), financeRole)));
        Assert.Equal(1, (await m.JsonAsync("/api/inbox")).GetProperty("total").GetInt32());
        Assert.Equal(0, (await f.JsonAsync("/api/inbox/count")).GetProperty("count").GetInt32());

        Assert.Equal(HttpStatusCode.Forbidden, (await Decide(f, id, ApprovalDecision.Approve, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Decide(m, id, ApprovalDecision.Approve, 1)).StatusCode);
        Assert.Equal(1, (await f.JsonAsync("/api/inbox/count")).GetProperty("count").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await Decide(f, id, ApprovalDecision.Approve, 2)).StatusCode);
        Assert.Equal("Approved", (await p.Approvals.As(App("portal-a")).JsonAsync($"/api/requests/{id}")).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await p.Approvals.As(App("portal-b")).GetAsync($"/api/requests/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await p.Approvals.As(User("stranger")).GetAsync($"/api/requests/{id}")).StatusCode);
    }

    [Fact]
    public async Task Reject_needs_a_reason_and_a_stale_page_cannot_decide()
    {
        var (id, manager, _) = await SubmitAsync();
        var m = p.Approvals.As(User(manager));
        Assert.Equal("comment_required", await (await Decide(m, id, ApprovalDecision.Reject, 1)).CodeAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(m, id, ApprovalDecision.Approve, 7)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Decide(m, id, ApprovalDecision.Reject, 1, "too costly")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(m, id, ApprovalDecision.Approve, 2)).StatusCode);
    }

    [Fact]
    public async Task Nobody_approves_their_own_request()
    {
        var self = New("self");
        var (id, manager, financeRole) = await SubmitAsync(self);
        (await Decide(p.Approvals.As(User(manager)), id, ApprovalDecision.Approve, 1)).EnsureSuccessStatusCode();
        var me = p.Approvals.As(User(self, financeRole));
        Assert.Equal(0, (await me.JsonAsync("/api/inbox")).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await Decide(me, id, ApprovalDecision.Approve, 2)).StatusCode);
    }

    [Fact]
    public async Task Two_approvers_at_once_only_one_wins()
    {
        var (id, manager, financeRole) = await SubmitAsync();
        (await Decide(p.Approvals.As(User(manager)), id, ApprovalDecision.Approve, 1)).EnsureSuccessStatusCode();
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            Decide(p.Approvals.As(User($"f{i}", financeRole)), id, ApprovalDecision.Approve, 2)));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(3, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Schema_uses_plain_upper_case_names()
    {
        await using var scope = p.Approvals.Services.CreateAsyncScope();
        var script = scope.ServiceProvider.GetRequiredService<ApprovalsDb>().Database.GenerateCreateScript();
        Assert.Contains("APPROVAL_REQUEST", script);
        Assert.Contains("NEXT_ATTEMPT_AT", script);
        Assert.DoesNotContain("\"ApprovalRequest\"", script);
    }

    [Fact]
    public void Development_sign_in_cannot_be_enabled_in_production()
    {
        var b = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder(["--environment=Production"]);
        b.Configuration["Auth:Mode"] = "Dev";
        Assert.Throws<InvalidOperationException>(() => Platform.ServiceKit.PlatformServiceExtensions.AddPlatformService<ApprovalsDb>(b));
    }
}
