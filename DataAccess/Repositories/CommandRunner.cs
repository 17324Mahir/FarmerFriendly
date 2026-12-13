using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Serialization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.DAL.Repositories;

public interface ICommandRunner
{
    Task<CommandResponse> RunAsync(CurrentActor actor, string operation, long? target, Guid? key,
        object body, Func<CommandScope, CancellationToken, Task> authorize,
        Func<CommandScope, CancellationToken, Task<CommandResponse>> execute, CancellationToken ct);
}

public sealed record CommandScope(HarvestBridgeDbContext Db, IServiceProvider Services);
public record CommandResponse(int Status, object Body, byte[]? Version = null);

internal sealed class CommandRunner(IServiceScopeFactory scopes) : ICommandRunner
{
    private sealed record SavedResult(int Status, JsonElement Body, byte[]? Version);

    public async Task<CommandResponse> RunAsync(CurrentActor actor, string operation, long? target, Guid? key,
        object body, Func<CommandScope, CancellationToken, Task> authorize,
        Func<CommandScope, CancellationToken, Task<CommandResponse>> execute, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        if (operation.Length > 64) throw new ArgumentOutOfRangeException(nameof(operation));
        if (key == Guid.Empty) throw new ArgumentException("A submission key must be a nonempty UUID.", nameof(key));
        var fingerprint = key.HasValue ? SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(body, ApiJson.Options)) : [];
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
                    throw new CommandException(503, "database_unavailable", "Retry this command with the same submission key.");
                await Task.Delay(TimeSpan.FromMilliseconds(80 * (attempt + 1)), ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new CommandException(412, "stale_version", "The resource changed during this command.");
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                throw new CommandException(409, "conflict", "The requested record is already in use.");
            }
        }
    }

    private async Task<CommandResponse> RunOnceAsync(CurrentActor actor, string operation, long? target, Guid? key,
        byte[] fingerprint, Func<CommandScope, CancellationToken, Task> authorize,
        Func<CommandScope, CancellationToken, Task<CommandResponse>> execute, CancellationToken ct)
    {
        await using var attempt = scopes.CreateAsyncScope();
        var db = attempt.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
        var scope = new CommandScope(db, attempt.ServiceProvider);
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
        if (!stillAuthorized) throw new CommandException(403, "forbidden", "Access denied.");
        await authorize(scope, ct);
        if (key.HasValue)
        {
            var saved = await FindCommandResultAsync(db, actor.CooperativeId, key.Value, ct);
            if (saved is not null)
            {
                if (saved.ActorId != actor.UserId || saved.Operation != operation || saved.TargetId != target ||
                    !saved.RequestHash.AsSpan().SequenceEqual(fingerprint))
                    throw new CommandException(409, "idempotency_conflict", "The submission key has already been used.");
                var prior = JsonSerializer.Deserialize<SavedResult>(saved.ResultJson, ApiJson.Options)!;
                await tx.CommitAsync(ct);
                return new CommandResponse(prior.Status == 201 ? 200 : prior.Status, prior.Body, prior.Version);
            }
        }
        var result = await execute(scope, ct);
        if (result.Status is < 200 or >= 300)
            throw new InvalidOperationException("Return a 2xx status for a successful command. Throw CommandException to reject it.");
        if (key.HasValue)
        {
            var response = new SavedResult(result.Status, JsonSerializer.SerializeToElement(result.Body, ApiJson.Options), result.Version);
            db.Add(new CommandResult
            {
                CooperativeId = actor.CooperativeId, ActorId = actor.UserId, Operation = operation, TargetId = target,
                SubmissionKey = key.Value, RequestHash = fingerprint, ResultJson = JsonSerializer.Serialize(response, ApiJson.Options),
                CommittedAtUtc = DateTime.UtcNow
            });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private static Task<CommandResult?> FindCommandResultAsync(HarvestBridgeDbContext db, int cooperativeId,
        Guid key, CancellationToken ct)
    {
        var results = db.Set<CommandResult>();
        if (!db.Database.IsSqlServer())
            return results.SingleOrDefaultAsync(c => c.CooperativeId == cooperativeId && c.SubmissionKey == key, ct);

        // The transaction-owned application lock serializes this exact key. Avoid locking the index
        // gap for an absent result, which can block unrelated keys while their commands hold other locks.
        var entity = db.Model.FindEntityType(typeof(CommandResult))!;
        var table = db.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        var statement = $"SELECT * FROM {table} WITH (READCOMMITTEDLOCK) WHERE [CooperativeId] = {{0}} AND [SubmissionKey] = {{1}}";
        return results.FromSqlRaw(statement, cooperativeId, key).SingleOrDefaultAsync(ct);
    }

    private static bool IsRetryable(Exception error)
    {
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
            if (cause is SqlException sql && (sql.IsTransient || sql.Number is -2 or 1205 or 1222 or 40613 or 51001))
                return true;
        return false;
    }
}
