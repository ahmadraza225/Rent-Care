using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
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
    SupabaseOptions options, ILogger<SupabaseBootstrapper> logger)
{
    private const long LockId = 7_265_841_001; // one instance at a time

    public async Task RunAsync(CancellationToken ct = default)
    {
        await using var guard = await source.OpenConnectionAsync(ct);
        await ExecuteAsync(guard, $"select pg_advisory_lock({LockId})", ct);
        try
        {
            await ApplySchemaAsync(guard, ct);
            if (options.SeedDemoData) await SeedAsync(ct);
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

    private async Task SeedAsync(CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        if (await db.Properties.AnyAsync(ct)) return;
        if (string.IsNullOrWhiteSpace(options.SeedPassword) || options.SeedPassword.Length < 8)
            throw new InvalidOperationException("Supabase:SeedDemoData needs Supabase:SeedPassword (at least 8 characters).");

        var data = new DemoDataStore();
        string[] showcase = [DemoDataStore.ManagerEmail, DemoDataStore.TenantEmail, DemoDataStore.WorkerEmail];
        await Parallel.ForEachAsync(data.Users, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (u, token) =>
        {
            // Only the showcase accounts can be used to sign in; every other sample person gets an unknown password
            var password = showcase.Contains(u.Email) ? options.SeedPassword : SupabaseDataSession.RandomPassword();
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
