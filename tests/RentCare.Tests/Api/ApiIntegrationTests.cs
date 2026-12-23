using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Domain.Enums;
using RentCare.Infrastructure.Http;

namespace RentCare.Tests.Api;

/// <summary>Runs RentCare.Api in-memory (demo data mode) and exercises auth, authorisation and the workflow over HTTP.</summary>
public class ApiIntegrationTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private async Task<HttpClient> ClientFor(string email)
    {
        var client = factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = RentCare.Infrastructure.Demo.DemoDataStore.DemoPassword }, RentCareJson.Options);
        res.EnsureSuccessStatusCode();
        var session = await res.Content.ReadFromJsonAsync<AuthSession>(RentCareJson.Options);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.AccessToken);
        return client;
    }

    [Fact]
    public async Task Health_reports_demo_mode()
    {
        var res = await factory.CreateClient().GetStringAsync("/health");
        Assert.Contains("\"dataMode\":\"Demo\"", res);
    }

    [Fact]
    public async Task Protected_endpoints_require_a_token()
    {
        var res = await factory.CreateClient().GetAsync("/api/properties");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_returns_problem_details()
    {
        var res = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = "sarah.mitchell@rentcare.demo", Password = "nope-nope" });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("invalid_credentials", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Role_policies_are_enforced()
    {
        var worker = await ClientFor("james.carter@rentcare.demo");
        Assert.Equal(HttpStatusCode.Forbidden, (await worker.GetAsync("/api/dashboard/manager")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await worker.GetAsync("/api/work-orders/mine")).StatusCode);

        var tenant = await ClientFor("emma.clarke@rentcare.demo");
        Assert.Equal(HttpStatusCode.Forbidden, (await tenant.GetAsync("/api/workers")).StatusCode);
    }

    [Fact]
    public async Task Validation_errors_return_422_with_field_errors()
    {
        var tenant = await ClientFor("emma.clarke@rentcare.demo");
        var res = await tenant.PostAsJsonAsync("/api/maintenance", new CreateMaintenanceRequest { Title = "x", Description = "y" }, RentCareJson.Options);
        Assert.Equal((HttpStatusCode)422, res.StatusCode);
        Assert.Contains("\"errors\"", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Workflow_over_http_tenant_to_manager_to_worker()
    {
        var tenant = await ClientFor("emma.clarke@rentcare.demo");
        var created = await (await tenant.PostAsJsonAsync("/api/maintenance", DemoHarness.LeakRequest(), RentCareJson.Options))
            .Content.ReadFromJsonAsync<MaintenanceRequestDetailDto>(RentCareJson.Options);
        Assert.Equal(RequestStatus.Submitted, created!.Status);

        var manager = await ClientFor("sarah.mitchell@rentcare.demo");
        var workers = await manager.GetFromJsonAsync<List<WorkerDto>>("/api/workers/suggestions?category=Plumbing", RentCareJson.Options);
        var james = workers!.First(w => w.Email == "james.carter@rentcare.demo");
        var assignRes = await manager.PostAsJsonAsync($"/api/maintenance/{created.Id}/assign", new AssignWorkerRequest { WorkerId = james.Id }, RentCareJson.Options);
        assignRes.EnsureSuccessStatusCode();

        var worker = await ClientFor("james.carter@rentcare.demo");
        var jobs = await worker.GetFromJsonAsync<List<WorkOrderDto>>("/api/work-orders/mine", RentCareJson.Options);
        var job = jobs!.Single(j => j.MaintenanceRequestId == created.Id);
        var accepted = await (await worker.PostAsync($"/api/work-orders/{job.Id}/accept", null)).Content.ReadFromJsonAsync<WorkOrderDto>(RentCareJson.Options);
        Assert.Equal(WorkOrderStatus.Accepted, accepted!.Status);
    }
}
