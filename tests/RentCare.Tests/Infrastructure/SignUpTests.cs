using System.Net;
using System.Net.Http.Json;
using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Domain.Enums;
using RentCare.Infrastructure.Demo;
using RentCare.Infrastructure.Http;

namespace RentCare.Tests.Infrastructure;

public class SignUpTests
{
    private readonly DemoDataStore _store = new();
    private DemoAuthService Auth => new(_store, new() { LatencyMs = 0 });

    private static RegisterRequest Request(UserRole role, Action<RegisterRequest>? change = null)
    {
        var r = new RegisterRequest { FullName = "New Person", Email = $"{Guid.NewGuid():N}@example.com", Role = role, Password = "111111", ConfirmPassword = "111111", AcceptTerms = true };
        change?.Invoke(r);
        return r;
    }

    [Theory]
    [InlineData(DemoDataStore.OwnerEmail, UserRole.Manager)]
    [InlineData(DemoDataStore.OwnerTenantEmail, UserRole.Tenant)]
    [InlineData(DemoDataStore.ManagerEmail, UserRole.Manager)]
    [InlineData(DemoDataStore.TenantEmail, UserRole.Tenant)]
    [InlineData(DemoDataStore.WorkerEmail, UserRole.Worker)]
    public async Task Sample_accounts_share_the_documented_password(string email, UserRole role)
    {
        var session = await Auth.LoginAsync(new LoginRequest { Email = email, Password = "111111" });
        Assert.Equal(role, session.User.Role);
    }

    [Fact]
    public void Sample_data_is_consistent_and_added_only_once()
    {
        Assert.Equal(_store.Users.Count, _store.Users.Select(u => u.Email.ToLowerInvariant()).Distinct().Count());
        Assert.Equal(_store.Requests.Count, _store.Requests.Select(r => r.ReferenceNumber).Distinct().Count());
        Assert.All(_store.Units.Where(u => u.Status == UnitStatus.Occupied), u => Assert.NotNull(_store.ActiveTenancyForUnit(u.Id)));
        Assert.True(_store.AvailableHomes().Count >= 8);
        var before = (_store.Users.Count, _store.Requests.Count, _store.Notices.Count);
        _store.AddShowcaseData();
        Assert.Equal(before, (_store.Users.Count, _store.Requests.Count, _store.Notices.Count));
    }

    [Fact]
    public async Task Tenant_signs_up_with_a_vacant_home_and_the_home_is_taken_afterwards()
    {
        var home = _store.AvailableHomes()[0];
        var session = await Auth.RegisterAsync(Request(UserRole.Tenant, r => r.UnitId = home.UnitId));
        Assert.Equal(UserRole.Tenant, session.User.Role);
        Assert.Equal(home.UnitId, _store.ActiveTenancy(_store.TenantByUser(session.User.Id)!.Id)!.UnitId);
        Assert.DoesNotContain(_store.AvailableHomes(), h => h.UnitId == home.UnitId);
        await Assert.ThrowsAsync<ValidationFailedException>(() => Auth.RegisterAsync(Request(UserRole.Tenant, r => r.UnitId = home.UnitId)));
        await Assert.ThrowsAsync<ValidationFailedException>(() => Auth.RegisterAsync(Request(UserRole.Tenant)));
    }

    [Fact]
    public async Task Worker_signs_up_with_trades()
    {
        var session = await Auth.RegisterAsync(Request(UserRole.Worker, r => r.Specialisations = [MaintenanceCategory.Plumbing]));
        Assert.Equal([MaintenanceCategory.Plumbing], _store.Workers.Single(w => w.UserId == session.User.Id).Specialisations);
    }

    [Theory]
    [InlineData(UserRole.Manager)]
    [InlineData(UserRole.Admin)]
    public async Task Staff_accounts_need_an_invitation(UserRole role) =>
        await Assert.ThrowsAsync<ValidationFailedException>(() => Auth.RegisterAsync(Request(role)));

    [Fact]
    public async Task Invitation_decides_the_role()
    {
        _store.InviteCodes["MANAGER1"] = (UserRole.Manager, null);
        var session = await Auth.RegisterAsync(Request(UserRole.Tenant, r => r.InviteCode = "MANAGER1"));
        Assert.Equal(UserRole.Manager, session.User.Role);
    }

    // ───────────── Session renewal in the client ─────────────

    private sealed class FakeServer(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => answer(request);
    }

    private static AuthSession Session(string token) =>
        new(new UserDto(Guid.NewGuid(), "a@example.com", "A", null, UserRole.Manager), token, "refresh-" + token, DateTimeOffset.UtcNow.AddHours(1), false);

    private static (ApiAuthService Auth, ApiClient Api) Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer)
    {
        var sessions = new ApiSessionStore { Session = Session("old") };
        var api = new ApiClient(new HttpClient(new FakeServer(answer)) { BaseAddress = new Uri("http://localhost/") }, sessions, new ServerActivity());
        return (new ApiAuthService(api, sessions), api);
    }

    [Fact]
    public async Task Parallel_requests_renew_an_expired_session_once()
    {
        var renewals = 0;
        var (auth, api) = Client(async request =>
        {
            await Task.Delay(20);
            if (request.RequestUri!.AbsolutePath == "/api/auth/refresh")
            {
                Interlocked.Increment(ref renewals);
                return new HttpResponseMessage { Content = JsonContent.Create(Session("new"), options: RentCareJson.Options) };
            }
            return request.Headers.Authorization?.Parameter == "new" ? new HttpResponseMessage { Content = JsonContent.Create(1) } : new HttpResponseMessage(HttpStatusCode.Unauthorized);
        });
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => api.GetAsync<int>("api/x")));
        Assert.Equal(1, renewals);
        Assert.Equal("new", auth.Session!.AccessToken);
    }

    [Fact]
    public async Task Connection_problem_while_renewing_does_not_sign_out()
    {
        var (auth, api) = Client(request => request.RequestUri!.AbsolutePath == "/api/auth/refresh"
            ? throw new HttpRequestException("offline") : Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        await Assert.ThrowsAsync<RentCareException>(() => api.GetAsync<int>("api/x"));
        Assert.NotNull(auth.Session);
    }

    [Fact]
    public async Task Refused_renewal_signs_out()
    {
        var (auth, api) = Client(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        await Assert.ThrowsAnyAsync<RentCareException>(() => api.GetAsync<int>("api/x"));
        Assert.Null(auth.Session);
    }

    [Fact]
    public async Task Sign_in_waits_while_the_server_starts()
    {
        var calls = 0;
        var (auth, _) = Client(_ => Task.FromResult(++calls == 1 ? new HttpResponseMessage(HttpStatusCode.BadGateway)
            : new HttpResponseMessage { Content = JsonContent.Create(Session("fresh"), options: RentCareJson.Options) }));
        await auth.LoginAsync(new LoginRequest { Email = "a@example.com", Password = "111111" });
        Assert.Equal("fresh", auth.Session!.AccessToken);
    }
}
