using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HarvestBridge.DAL.EF;

internal sealed class DatabaseNotConfiguredException()
    : InvalidOperationException("Set ConnectionStrings:HarvestBridge to configure the SQL Server connection.");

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
