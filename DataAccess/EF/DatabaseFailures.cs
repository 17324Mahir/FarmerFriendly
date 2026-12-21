using System.Net.Sockets;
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
                cause is SqlException sql && (sql.IsTransient || sql.Number is -2 or 4060 or 40613 or 40615 ||
                    IsNetworkFailure(sql)))
                return true;
        }

        return false;
    }

    private static bool IsNetworkFailure(SqlException sql)
    {
        // SqlClient can report the transport error number without an inner SocketException.
        // Class 20 and above indicate a fatal connection error.
        if (sql.Class >= 20 && sql.Number is 53 or 258 or 10060 or 10061)
            return true;

        for (var cause = sql.InnerException; cause is not null; cause = cause.InnerException)
        {
            if (cause is SocketException socket && socket.SocketErrorCode is
                SocketError.ConnectionRefused or SocketError.ConnectionReset or SocketError.ConnectionAborted or
                SocketError.TimedOut or SocketError.HostUnreachable or SocketError.NetworkUnreachable or
                SocketError.HostNotFound)
                return true;
        }

        return false;
    }
}
