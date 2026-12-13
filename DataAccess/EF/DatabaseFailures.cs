using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.DAL.EF;

public static class DatabaseFailures
{
    public static bool IsProviderError(Exception exception) => exception is SqlException or DbUpdateException;

    public static bool IsUnavailable(Exception exception)
    {
        for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
        {
            if (cause is DatabaseNotConfiguredException ||
                cause is SqlException sql && (sql.IsTransient || sql.Number is -2 or 4060 or 40613 or 40615))
                return true;
        }

        return false;
    }
}
