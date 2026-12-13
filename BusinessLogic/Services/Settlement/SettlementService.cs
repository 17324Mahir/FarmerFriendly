using HarvestBridge.BLL.DTOs.Settlement;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.BLL.Services.Settlement.Exports;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Settlement;

public sealed class SettlementService(SalesScope scope, SettlementRepository repository, ICommandRunner commands)
{
    public async Task<object> ReadSummaryAsync(CurrentActor actor, long orderId, CancellationToken ct)
    {
        var order = await SettlementOrderFacts.ReadAsync(scope, actor, orderId, ct);
        var ledger = await SettlementLedger.ReadAsync(repository, orderId, ct);
        var balance = ledger.Balance();
        Dictionary<long, long> dispatch = [];
        if (ledger.Receipt is null && order.PlanState == "Confirmed" &&
            scope.TryPort<ISettlementShipmentEvidence>() is { } shipment)
            dispatch = await SettlementReceipts.DispatchAsync(shipment, scope, order, ct);

        return new
        {
            OrderId = orderId, ReceiptId = ledger.Receipt?.Id, ReceiptIssued = ledger.Receipt is not null,
            AdvancesPaidBdt = ledger.AdvancesPaid, balance.BalanceDueBdt, balance.RefundableCreditBdt,
            Lines = order.Lines.Select(line => new {
                line.OrderLineId, DispatchedG = dispatch.TryGetValue(line.OrderLineId, out var grams) ? (long?)grams : null,
                AdvanceDueBdt = line.RequiredAdvanceBdt, AdvancePaidBdt = ledger.AdvanceFor(line.OrderLineId)
            }).ToArray(),
            Payments = actor.Role == ParticipantRoles.Coordinator ? ledger.Payments.Select(payment => new {
                PaymentId = payment.Id, payment.OrderLineId, payment.Kind, payment.Method, payment.Amount,
                payment.Reference, payment.RecordedBy, payment.OccurredAtUtc, payment.RecordedAtUtc
            }).ToArray() : null
        };
    }

    public Task<CommandResponse> RecordPaymentAsync(CurrentActor actor, long orderId, RecordPayment command,
        IReadOnlyList<string?> submission, CancellationToken ct)
    {
        command = SettlementPayments.Normalize(command);
        return ForUpdate(actor, ParticipantRoles.Coordinator, orderId, "record-payment", command, submission,
            (s, store, order, token) => SettlementPayments.RecordAsync(s, store, order, actor, command, token), ct);
    }

    public Task<CommandResponse> IssueReceiptAsync(CurrentActor actor, long orderId, IssueReceipt command,
        IReadOnlyList<string?> submission, CancellationToken ct)
    {
        command = SettlementReceipts.Normalize(command);
        return ForUpdate(actor, ParticipantRoles.Buyer, orderId, "issue-receipt", command, submission,
            (s, store, order, token) => SettlementReceipts.IssueAsync(s, store, order, actor, command, token), ct);
    }

    public async Task<object> ReadReceiptAsync(CurrentActor actor, long orderId, long receiptId, CancellationToken ct)
    {
        await SettlementOrderFacts.ReadAsync(scope, actor, orderId, ct);
        return SettlementReceipts.View(await SettlementReceipts.ReadAsync(repository, orderId, receiptId, ct));
    }

    public async Task<ExportFile> ExportReceiptAsync(CurrentActor actor, long orderId, long receiptId, string format,
        CancellationToken ct)
    {
        await SettlementOrderFacts.ReadAsync(scope, actor, orderId, ct);
        var receipt = await SettlementReceipts.ReadAsync(repository, orderId, receiptId, ct);
        return ReceiptExport.Render(format, receipt)
            ?? throw new SalesError(404, "export_format_not_found", "Choose the HTML or CSV receipt format.");
    }

    public async Task<object> ListDisputesAsync(CurrentActor actor, long orderId, string? cursor, CancellationToken ct)
    {
        await SettlementOrderFacts.ReadAsync(scope, actor, orderId, ct);
        return await SettlementDisputes.ListAsync(repository, orderId, cursor, ct);
    }

    public Task<CommandResponse> OpenDisputeAsync(CurrentActor actor, long orderId, OpenDispute command,
        IReadOnlyList<string?> submission, CancellationToken ct)
    {
        command = command with { Reason = command.Reason.Trim() };
        return ForUpdate(actor, ParticipantRoles.Buyer, orderId, "open-dispute", command, submission,
            (_, store, order, token) => SettlementDisputes.OpenAsync(store, order, actor, command, token), ct);
    }

    public Task<CommandResponse> ResolveDisputeAsync(CurrentActor actor, long orderId, long disputeId,
        ResolveDispute command, IReadOnlyList<string?> submission, IReadOnlyList<string?> versions, CancellationToken ct)
    {
        command = command with { Decision = command.Decision.Trim() };
        return ForUpdate(actor, ParticipantRoles.Coordinator, orderId, "resolve-dispute",
            new { DisputeId = disputeId, command.Decision }, submission,
            (s, store, order, token) => SettlementDisputes.ResolveAsync(s, store, order, actor, disputeId, command, versions, token), ct);
    }

    private async Task<CommandResponse> ForUpdate(CurrentActor actor, string role, long orderId,
        string operation, object command, IReadOnlyList<string?> submission,
        Func<SalesScope, SettlementRepository, SettlementOrder, CancellationToken, Task<SalesResult>> execute,
        CancellationToken ct)
    {
        if (actor.Role != role)
            throw new SalesError(403, "forbidden", "Access denied.");

        var planId = await SettlementOrderFacts.FindPlanAsync(scope, orderId, ct);
        var key = SalesHttp.ParseSubmissionKey(submission);
        SettlementOrder? order = null;
        return await commands.RunSalesAsync(actor, operation, orderId, key, command,
            async (attempt, token) =>
            {
                order = await SettlementOrderFacts.LoadAsync(attempt, actor, planId, orderId, token);
            },
            (attempt, token) => execute(attempt, attempt.Port<SettlementRepository>(), order!, token), ct);
    }
}

internal static class SettlementRegistration
{
    internal static IServiceCollection AddSettlement(this IServiceCollection services) => services
        .AddScoped<SettlementService>()
        .AddScoped<ISettlementOrders, SettlementLedger>()
        .AddScoped<IAdvanceGate, AdvanceGate>();
}
