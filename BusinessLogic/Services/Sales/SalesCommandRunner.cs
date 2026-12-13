using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Sales;

internal static class SalesCommandRunner
{
    internal static Task<CommandResponse> RunSalesAsync(this ICommandRunner runner, CurrentActor actor, string operation,
        long? target, Guid? key, object body, Func<SalesScope, CancellationToken, Task> authorize,
        Func<SalesScope, CancellationToken, Task<SalesResult>> execute, CancellationToken ct) =>
        runner.RunAsync(actor, operation, target, key, body,
            (scope, token) => authorize(scope.Services.GetRequiredService<SalesScope>(), token),
            async (scope, token) => await execute(scope.Services.GetRequiredService<SalesScope>(), token), ct);
}
