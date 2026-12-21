using Microsoft.Extensions.Caching.Memory;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;
using RentCare.Infrastructure.AI;
using RentCare.Infrastructure.Caching;
using RentCare.Infrastructure.Demo;
using RentCare.Infrastructure.Offline;

namespace RentCare.Tests.Infrastructure;

public class TriageAndRetrievalTests
{
    [Theory]
    [InlineData("Leaking pipe", "Water dripping under the sink", MaintenanceCategory.Plumbing)]
    [InlineData("Socket sparking", "There was a burning smell from the plug socket", MaintenanceCategory.Electrical)]
    [InlineData("Mice in kitchen", "Found droppings behind the fridge", MaintenanceCategory.PestControl)]
    [InlineData("Boiler fault", "Radiator cold and boiler pressure low", MaintenanceCategory.Heating)]
    public void Triage_picks_category(string title, string desc, MaintenanceCategory expected) =>
        Assert.Equal(expected, TriageRules.Suggest(title, desc).Category);

    [Fact]
    public void Triage_flags_emergencies_with_safety_advice()
    {
        var s = TriageRules.Suggest("Smell of gas", "Strong gas smell in the kitchen");
        Assert.Equal(Priority.Emergency, s.Priority);
        Assert.NotNull(s.SafetyAdvice);
    }

    [Fact]
    public async Task Retriever_finds_relevant_policy_and_respects_visibility()
    {
        var store = new DemoDataStore();
        var retriever = new LexicalKnowledgeRetriever(() => store.Documents);
        var tenantHits = await retriever.SearchAsync("what should I do if I smell gas", UserRole.Tenant);
        Assert.NotEmpty(tenantHits);
        Assert.Equal("Emergency Repairs Policy", tenantHits[0].DocumentTitle);

        var contractorForTenant = await retriever.SearchAsync("contractor site safety accept jobs before arrival", UserRole.Tenant);
        Assert.DoesNotContain(contractorForTenant, c => c.DocumentTitle == "Contractor Site Safety Standards");
        var contractorForWorker = await retriever.SearchAsync("contractor site safety accept jobs before arrival", UserRole.Worker);
        Assert.Contains(contractorForWorker, c => c.DocumentTitle == "Contractor Site Safety Standards");
    }

    [Fact]
    public async Task Assistant_answers_with_sources_or_admits_it_does_not_know()
    {
        var store = new DemoDataStore();
        var user = new TestUser();
        var tenant = store.Users.Single(u => u.Email == DemoDataStore.TenantEmail);
        user.User = new UserDto(tenant.Id, tenant.Email, tenant.FullName, null, UserRole.Tenant);
        var ai = new RetrievalOnlyAIService(new LexicalKnowledgeRetriever(() => store.Documents), user, null!);

        var answer = await ai.AskAsync(new AiChatRequest { Question = "How do I top up boiler pressure?" });
        Assert.NotEmpty(answer.Sources);
        Assert.Contains("Heating", answer.Sources[0].Title);

        var unknown = await ai.AskAsync(new AiChatRequest { Question = "quantum spaceship warranty" });
        Assert.Empty(unknown.Sources);
        Assert.Contains("couldn't find", unknown.Answer);
    }
}

public class CacheTests
{
    [Fact]
    public async Task Caches_values_and_invalidates_by_prefix()
    {
        var cache = new MemoryCacheService(new MemoryCache(new MemoryCacheOptions()));
        var calls = 0;
        Task<int> Factory(CancellationToken _) { calls++; return Task.FromResult(calls); }

        Assert.Equal(1, await cache.GetOrCreateAsync("properties:list:", Factory));
        Assert.Equal(1, await cache.GetOrCreateAsync("properties:list:", Factory));
        cache.RemoveByPrefix(CacheKeys.Properties);
        Assert.Equal(2, await cache.GetOrCreateAsync("properties:list:", Factory));
    }
}

public class SqliteOfflineStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"rentcare-test-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task Saves_and_reads_cached_items()
    {
        var store = SqliteOfflineStore.ForFile(_path);
        var dto = new NoticeDto(Guid.NewGuid(), null, "All properties", "Water off", "Body text", NoticeCategory.Maintenance, true, DateTimeOffset.UtcNow, null, "Sarah");
        await store.SaveAsync(OfflineCollections.Notices, dto.Id.ToString(), dto);
        await store.SaveAsync(OfflineCollections.Notices, dto.Id.ToString(), dto with { Title = "Water off (updated)" });

        var all = await store.GetAllAsync<NoticeDto>(OfflineCollections.Notices);
        var item = Assert.Single(all);
        Assert.Equal("Water off (updated)", item.Title);
        Assert.Equal(NoticeCategory.Maintenance, item.Category);
        Assert.NotNull(await store.GetLastUpdatedAsync(OfflineCollections.Notices));
    }

    [Fact]
    public async Task Outbox_tracks_pending_completed_and_failed_operations()
    {
        var store = SqliteOfflineStore.ForFile(_path);
        var op1 = new PendingOperation(Guid.NewGuid(), OfflineOperations.WorkOrderNote, "WorkOrder", Guid.NewGuid(), "{\"message\":\"a\"}", DateTimeOffset.UtcNow, 0, null);
        var op2 = op1 with { Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.UtcNow.AddSeconds(1) };
        await store.EnqueueAsync(op1);
        await store.EnqueueAsync(op2);
        Assert.Equal(2, (await store.GetPendingAsync()).Count);

        await store.MarkCompletedAsync(op1.Id);
        await store.MarkFailedAsync(op2.Id, "validation");
        var pending = Assert.Single(await store.GetPendingAsync());
        Assert.Equal(1, pending.Attempts);
        Assert.Equal("validation", pending.LastError);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch (IOException) { }
    }
}
