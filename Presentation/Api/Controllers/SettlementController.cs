using HarvestBridge.BLL.DTOs.Settlement;
using HarvestBridge.BLL.Services.Settlement;
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Controllers;

[ApiController]
[Authorize(Roles = ParticipantRoles.Buyer + "," + ParticipantRoles.Coordinator)]
[Route("api/v1/orders/{orderId:long:min(1)}")]
public sealed class SettlementController(SettlementService settlement) : SalesApiController
{
    [HttpGet("settlement")]
    public async Task<IActionResult> Summary(long orderId, CancellationToken ct) =>
        Ok(await settlement.ReadSummaryAsync(Actor, orderId, ct));

    [HttpPost("payments")]
    [Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> Payment(long orderId, RecordPayment command, CancellationToken ct) =>
        Result(await settlement.RecordPaymentAsync(Actor, orderId, command, SubmissionHeaders, ct));

    [HttpPost("receipts")]
    [Authorize(Policy = ParticipantRoles.Buyer)]
    public async Task<IActionResult> Receive(long orderId, IssueReceipt command, CancellationToken ct) =>
        Result(await settlement.IssueReceiptAsync(Actor, orderId, command, SubmissionHeaders, ct));

    [HttpGet("receipts/{receiptId:long:min(1)}")]
    public async Task<IActionResult> Receipt(long orderId, long receiptId, CancellationToken ct) =>
        Ok(await settlement.ReadReceiptAsync(Actor, orderId, receiptId, ct));

    [HttpGet("receipts/{receiptId:long:min(1)}/exports/{format}")]
    public async Task<IActionResult> Export(long orderId, long receiptId, string format, CancellationToken ct)
    {
        var document = await settlement.ExportReceiptAsync(Actor, orderId, receiptId, format, ct);
        return File(document.Content, document.ContentType, document.DownloadName);
    }

    [HttpGet("disputes")]
    public async Task<IActionResult> ListDisputes(long orderId, [FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await settlement.ListDisputesAsync(Actor, orderId, cursor, ct));

    [HttpPost("disputes")]
    [Authorize(Policy = ParticipantRoles.Buyer)]
    public async Task<IActionResult> Dispute(long orderId, OpenDispute command, CancellationToken ct) =>
        Result(await settlement.OpenDisputeAsync(Actor, orderId, command, SubmissionHeaders, ct));

    [HttpPost("disputes/{disputeId:long:min(1)}/resolve")]
    [Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> Resolve(long orderId, long disputeId, ResolveDispute command, CancellationToken ct) =>
        Result(await settlement.ResolveDisputeAsync(Actor, orderId, disputeId, command, SubmissionHeaders, VersionHeaders, ct));
}
