using HarvestBridge.Api.Modules.Sales;
using HarvestBridge.Api.Modules.Sales.Contracts;
using HarvestBridge.Api.Modules.Settlement.Exports;
using HarvestBridge.Api.Platform.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Api.Modules.Settlement;

[ApiController]
[Authorize(Roles = ParticipantRoles.Buyer + "," + ParticipantRoles.Coordinator)]
[Route("api/v1/orders/{orderId:long:min(1)}")]
public sealed class SettlementController(SalesScope scope) : SalesApiController
{
    [HttpGet("settlement")]
    public async Task<IActionResult> Summary(long orderId, CancellationToken ct)
    {
        var actor = Actor;
        var order = await SettlementOrderFacts.ReadAsync(scope, actor, orderId, ct);
        var ledger = await SettlementLedger.ReadAsync(scope, orderId, ct);
        var balance = ledger.Balance();
        Dictionary<long, long> dispatch = [];
        if (ledger.Receipt is null && order.PlanState == "Confirmed" &&
            scope.TryPort<ISettlementShipmentEvidence>() is { } shipment)
            dispatch = await SettlementReceipts.DispatchAsync(shipment, scope, order, ct);

        return Ok(new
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
        });
    }

    [HttpPost("payments")]
    [Authorize(Policy = ParticipantRoles.Coordinator)]
    public Task<IActionResult> Payment(long orderId, RecordPayment command, CancellationToken ct)
    {
        command = SettlementPayments.Normalize(command);
        return ForUpdate(orderId, "record-payment", command,
            (s, order, actor, token) => SettlementPayments.RecordAsync(s, order, actor, command, token), ct);
    }

    [HttpPost("receipts")]
    [Authorize(Policy = ParticipantRoles.Buyer)]
    public Task<IActionResult> Receive(long orderId, IssueReceipt command, CancellationToken ct)
    {
        command = SettlementReceipts.Normalize(command);
        return ForUpdate(orderId, "issue-receipt", command,
            (s, order, actor, token) => SettlementReceipts.IssueAsync(s, order, actor, command, token), ct);
    }

    [HttpGet("receipts/{receiptId:long:min(1)}")]
    public async Task<IActionResult> Receipt(long orderId, long receiptId, CancellationToken ct)
    {
        await SettlementOrderFacts.ReadAsync(scope, Actor, orderId, ct);
        return Ok(SettlementReceipts.View(await SettlementReceipts.ReadAsync(scope, orderId, receiptId, ct)));
    }

    [HttpGet("receipts/{receiptId:long:min(1)}/exports/{format}")]
    public async Task<IActionResult> Export(long orderId, long receiptId, string format, CancellationToken ct)
    {
        await SettlementOrderFacts.ReadAsync(scope, Actor, orderId, ct);
        var receipt = await SettlementReceipts.ReadAsync(scope, orderId, receiptId, ct);
        var document = ReceiptExport.Render(format, receipt)
            ?? throw new SalesError(404, "export_format_not_found", "Choose the HTML or CSV receipt format.");
        return File(document.Content, document.ContentType, document.DownloadName);
    }

    [HttpGet("disputes")]
    public async Task<IActionResult> ListDisputes(long orderId, [FromQuery] string? cursor, CancellationToken ct)
    {
        await SettlementOrderFacts.ReadAsync(scope, Actor, orderId, ct);
        return Ok(await SettlementDisputes.ListAsync(scope, orderId, cursor, ct));
    }

    [HttpPost("disputes")]
    [Authorize(Policy = ParticipantRoles.Buyer)]
    public Task<IActionResult> Dispute(long orderId, OpenDispute command, CancellationToken ct)
    {
        command = command with { Reason = command.Reason.Trim() };
        return ForUpdate(orderId, "open-dispute", command,
            (s, order, actor, token) => SettlementDisputes.OpenAsync(s, order, actor, command, token), ct);
    }

    [HttpPost("disputes/{disputeId:long:min(1)}/resolve")]
    [Authorize(Policy = ParticipantRoles.Coordinator)]
    public Task<IActionResult> Resolve(long orderId, long disputeId, ResolveDispute command, CancellationToken ct)
    {
        command = command with { Decision = command.Decision.Trim() };
        return ForUpdate(orderId, "resolve-dispute", new { DisputeId = disputeId, command.Decision },
            (s, order, actor, token) => SettlementDisputes.ResolveAsync(s, order, actor, disputeId, command, Request, token), ct);
    }

    private async Task<IActionResult> ForUpdate(long orderId, string operation, object command,
        Func<SalesScope, SettlementOrder, CurrentActor, CancellationToken, Task<SalesResult>> execute,
        CancellationToken ct)
    {
        var actor = Actor;
        var planId = await SettlementOrderFacts.FindPlanAsync(scope, orderId, ct);
        SettlementOrder? order = null;
        return await Command(operation, orderId, command,
            async (s, token) => { order = await SettlementOrderFacts.LoadAsync(s, actor, planId, orderId, token); },
            (s, token) => execute(s, order!, actor, token), ct);
    }
}

internal static class SettlementRegistration
{
    internal static IServiceCollection AddSettlement(this IServiceCollection services) => services
        .AddScoped<ISettlementOrders, SettlementLedger>()
        .AddScoped<IAdvanceGate, AdvanceGate>();
}
