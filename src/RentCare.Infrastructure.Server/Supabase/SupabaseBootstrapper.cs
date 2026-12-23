using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using RentCare.Domain.Entities;
using RentCare.Domain.Enums;
using RentCare.Infrastructure.Demo;
using RentCare.Infrastructure.Server.Background;
using RentCare.Infrastructure.Server.Persistence;

namespace RentCare.Infrastructure.Server.Supabase;

/// <summary>Prepares the Supabase project at startup: applies database/schema.sql once and optionally adds the sample portfolio.</summary>
public sealed class SupabaseBootstrapper(NpgsqlDataSource source, IDbContextFactory<RentCareDbContext> contexts, SupabaseAuthClient auth,
    SupabaseOptions options, IServiceScopeFactory scopes, ILogger<SupabaseBootstrapper> logger)
{
    private const long LockId = 7_265_841_001; // one instance at a time

    public async Task RunAsync(CancellationToken ct = default)
    {
        await using var guard = await source.OpenConnectionAsync(ct);
        await ExecuteAsync(guard, $"select pg_advisory_lock({LockId})", ct);
        try
        {
            await ApplySchemaAsync(guard, ct);
            await ExecuteAsync(guard, """
                create table if not exists public.app_upgrades (name text primary key, applied_at timestamptz not null default now());
                alter table public.app_upgrades enable row level security;
                """, ct);
            await UpgradeOnceAsync(guard, "manager-invitations", () => ExecuteAsync(guard, """
                alter table public.invite_codes drop constraint if exists invite_codes_role_check;
                alter table public.invite_codes add constraint invite_codes_role_check check (role in ('Tenant','Worker','Manager'));
                """, ct), ct);
            if (!options.SeedDemoData) return;
            await SeedAsync(ct);
            await UpgradeOnceAsync(guard, "showcase-data", () => AddShowcaseDataAsync(ct), ct);
            await UpgradeOnceAsync(guard, "sample-passwords", () => SetSamplePasswordsAsync(ct), ct);
        }
        finally { await ExecuteAsync(guard, $"select pg_advisory_unlock({LockId})", CancellationToken.None); }
    }

    private async Task ApplySchemaAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        await using (var check = new NpgsqlCommand("select to_regclass('public.data_version') is not null, to_regclass('public.users') is not null", connection))
        await using (var reader = await check.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            if (reader.GetBoolean(0)) return;
            if (reader.GetBoolean(1))
                throw new InvalidOperationException("The database already has a public.users table that this version of RentCare did not create. Nothing was changed.");
        }
        await using var stream = typeof(SupabaseBootstrapper).Assembly.GetManifestResourceStream("schema.sql")!;
        var sql = await new StreamReader(stream).ReadToEndAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await ExecuteAsync(connection, sql, ct);
        await tx.CommitAsync(ct);
        logger.LogInformation("Applied database/schema.sql to the Supabase project");
    }

    /// <summary>Runs a change to an existing database once. Every change is safe to repeat if the first attempt was interrupted.</summary>
    private async Task UpgradeOnceAsync(NpgsqlConnection connection, string name, Func<Task> apply, CancellationToken ct)
    {
        await using (var check = new NpgsqlCommand("select exists (select 1 from public.app_upgrades where name = $1)", connection) { Parameters = { new() { Value = name } } })
            if (await check.ExecuteScalarAsync(ct) is true) return;
        await apply();
        await using var done = new NpgsqlCommand("insert into public.app_upgrades (name) values ($1)", connection) { Parameters = { new() { Value = name } } };
        await done.ExecuteNonQueryAsync(ct);
        logger.LogInformation("Database upgrade '{Name}' applied", name);
    }

    private async Task AddShowcaseDataAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<SupabaseDataSession>();
        await session.OpenWriteAsync(ct);
        session.Store.AddShowcaseData();
        await session.CommitAsync(ct);
    }

    /// <summary>Sample accounts share one known password. Accounts people registered themselves are not touched.</summary>
    private async Task SetSamplePasswordsAsync(CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var samples = new DemoDataStore().Users.Select(u => u.Id).ToList();
        var present = await db.Users.Where(u => samples.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
        await Parallel.ForEachAsync(present, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (id, token) => await auth.UpdateUserAsync(id, new { password = DemoDataStore.DemoPassword }, token));
    }

    private async Task SeedAsync(CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        if (await db.Properties.AnyAsync(ct)) return;

        var data = new DemoDataStore();
        await Parallel.ForEachAsync(data.Users, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (u, token) =>
        {
            const string password = DemoDataStore.DemoPassword;
            if (await auth.UserExistsAsync(u.Id, token)) await auth.UpdateUserAsync(u.Id, new { password }, token); // earlier attempt was interrupted
            else await auth.CreateUserAsync(u.Id, u.Email, password, u.FullName, token);
        });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var u in data.Users) db.Attach(u).State = EntityState.Modified; // rows were inserted by on_auth_user_created
        db.AddRange(data.Properties);
        db.AddRange(data.Units);
        db.AddRange(data.Tenants);
        db.AddRange(data.Tenancies);
        db.AddRange(data.Workers);
        db.AddRange(data.Requests);
        db.AddRange(data.WorkOrders);
        db.AddRange(data.Attachments);
        db.AddRange(data.Notifications);
        db.AddRange(data.Notices);
        db.AddRange(data.Documents);
        // The demo codes are printed in the public repository, so a real project gets random ones
        foreach (var (role, unitId) in data.InviteCodes.Values)
            db.Add(new InviteCode { Code = (role == UserRole.Tenant ? "HOME" : "CREW") + RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 8), Role = role, UnitId = unitId });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        logger.LogInformation("Added the sample portfolio: {Users} users, {Requests} requests", data.Users.Count, data.Requests.Count);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 120 };
        await command.ExecuteNonQueryAsync(ct);
    }
}
