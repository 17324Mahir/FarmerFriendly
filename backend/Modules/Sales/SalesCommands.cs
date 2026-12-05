using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using HarvestBridge.Api.Platform.Identity;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace HarvestBridge.Api.Modules.Sales;

public sealed class SalesScope(HarvestBridgeDbContext db, IServiceProvider services)
{
    public HarvestBridgeDbContext Db { get; } = db;

    public T Port<T>() where T : class => services.GetService<T>() ??
        throw new SalesError(503, "module_unavailable", "A required module is not connected.");

    public async Task<SalesPlan> LockPlan(long id, CancellationToken ct)
    {
        if (Db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A plan lock requires an open command transaction.");
        var plans = Db.Set<SalesPlan>();
        var query = plans.Where(p => p.Id == id);
        if (Db.Database.IsSqlServer())
        {
            var entity = Db.Model.FindEntityType(typeof(SalesPlan))!;
            var table = Db.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
            // Only the EF-mapped, quoted table name is interpolated. The resource ID is a SQL parameter.
            var statement = $"SELECT * FROM {table} WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {{0}}";
            query = plans.FromSqlRaw(statement, id);
        }
        return await query.SingleOrDefaultAsync(ct) ?? throw new SalesError(404, "not_found", "Plan not found.");
    }

    public void TouchPlan(SalesPlan plan) => Db.Entry(plan).Property(p => p.State).IsModified = true;
}

internal sealed class SalesCommands(IServiceScopeFactory scopes)
{
    private sealed record SavedResult(int Status, JsonElement Body, byte[]? Version);

    public async Task<SalesResult> RunAsync(CurrentActor actor, string operation, long? target, Guid? key,
        object body, Func<SalesScope, CancellationToken, Task> authorize,
        Func<SalesScope, CancellationToken, Task<SalesResult>> execute, CancellationToken ct)
    {
        var fingerprint = key.HasValue ? SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(body, SalesJson.Options)) : [];
        // Each retry starts with a fresh tracker and connection, including after an uncertain commit.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await RunOnceAsync(actor, operation, target, key, fingerprint, authorize, execute, ct);
            }
            catch (Exception ex) when (key.HasValue && IsRetryable(ex))
            {
                if (attempt >= 2)
                    throw new SalesError(503, "database_unavailable", "Retry this command with the same submission key.");
                await Task.Delay(TimeSpan.FromMilliseconds(80 * (attempt + 1)), ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new SalesError(412, "stale_version", "The resource changed during this command.");
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                throw new SalesError(409, "conflict", "The requested record is already in use.");
            }
        }
    }

    private async Task<SalesResult> RunOnceAsync(CurrentActor actor, string operation, long? target, Guid? key,
        byte[] fingerprint, Func<SalesScope, CancellationToken, Task> authorize,
        Func<SalesScope, CancellationToken, Task<SalesResult>> execute, CancellationToken ct)
    {
        await using var attempt = scopes.CreateAsyncScope();
        var scope = attempt.ServiceProvider.GetRequiredService<SalesScope>();
        var db = scope.Db;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (key.HasValue && db.Database.IsSqlServer())
        {
            var resource = $"HarvestBridge:command:{actor.CooperativeId}:{key.Value:D}";
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DECLARE @result int; EXEC @result=sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000; IF @result < 0 THROW 51001, 'Command lock unavailable.', 1;", ct);
        }

        var stillAuthorized = await (from user in db.Users
            join membership in db.UserRoles on user.Id equals membership.UserId
            join role in db.Roles on membership.RoleId equals role.Id
            where user.Id == actor.UserId && user.CooperativeId == actor.CooperativeId
                && user.IsActive && role.Name == actor.Role
            select user.Id).AnyAsync(ct);
        if (!stillAuthorized) throw new SalesError(403, "forbidden", "Access denied.");
        await authorize(scope, ct);
        if (key.HasValue)
        {
            var saved = await db.Set<CommandResult>().SingleOrDefaultAsync(c =>
                c.CooperativeId == actor.CooperativeId && c.SubmissionKey == key.Value, ct);
            if (saved is not null)
            {
                if (saved.ActorId != actor.UserId || saved.Operation != operation || saved.TargetId != target ||
                    !saved.RequestHash.AsSpan().SequenceEqual(fingerprint))
                    throw new SalesError(409, "idempotency_conflict", "The submission key has already been used.");
                var prior = JsonSerializer.Deserialize<SavedResult>(saved.ResultJson, SalesJson.Options)!;
                await tx.CommitAsync(ct);
                return new SalesResult(prior.Status == 201 ? 200 : prior.Status, prior.Body, prior.Version);
            }
        }
        var result = await execute(scope, ct);
        if (key.HasValue)
        {
            var response = new SavedResult(result.Status, JsonSerializer.SerializeToElement(result.Body, SalesJson.Options), result.Version);
            db.Add(new CommandResult
            {
                CooperativeId = actor.CooperativeId, ActorId = actor.UserId, Operation = operation, TargetId = target,
                SubmissionKey = key.Value, RequestHash = fingerprint, ResultJson = JsonSerializer.Serialize(response, SalesJson.Options),
                CommittedAtUtc = DateTime.UtcNow
            });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private static bool IsRetryable(Exception error)
    {
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
            if (cause is SqlException sql && (sql.IsTransient || sql.Number is -2 or 1205 or 1222 or 40613 or 51001))
                return true;
        return false;
    }
}
