using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HarvestBridge.Api.Platform.Persistence;

internal sealed class DatabaseNotConfiguredException()
    : InvalidOperationException("Set ConnectionStrings:HarvestBridge to connect the backend to SQL Server.");

// Account bootstrap and liveness do not need SQL. Report missing configuration on first database use.
internal sealed class MissingDatabaseConnection : DbConnectionInterceptor
{
    public override InterceptionResult ConnectionOpening(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result) =>
        throw new DatabaseNotConfiguredException();

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
        CancellationToken cancellationToken = default) =>
        throw new DatabaseNotConfiguredException();
}
