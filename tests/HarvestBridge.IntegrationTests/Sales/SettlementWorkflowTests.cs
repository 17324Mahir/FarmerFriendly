using System.Globalization;
using System.Net;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Settlement;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests.Sales;

public sealed class SettlementWorkflowTests
{
    [Fact]
    public Task Appendix_A_receipts_use_real_payments_and_keep_export_balances_frozen() =>
        VerifyAppendixA(null);

    [SqlServerFact]
    public Task Appendix_A_receipts_use_real_payments_and_keep_export_balances_frozen_on_SQL_Server() =>
        VerifyAppendixA(Environment.GetEnvironmentVariable(IsolatedSqlServer.Variable));

    private static async Task VerifyAppendixA(string? sqlServer)
    {
        await using var api = new SalesApi(sqlServer, useRealSettlement: true);
        await api.Initialize();
        using var coordinator = await api.Browser("coordinator");
        using var unrelatedCoordinator = await api.Browser("other-coordinator");
        using var a = await api.Browser("buyer-a");
        using var b = await api.Browser("buyer-b");
        using var anonymous = await api.Browser();
        var confirmation = await Confirm(coordinator, a, b);
        var orderA = await ReadOrder(a, confirmation, "101");
        var orderB = await ReadOrder(b, confirmation, "102");
        var summaryA = orderA.Path + "/settlement";
        var summaryB = orderB.Path + "/settlement";

        await anonymous.Send(HttpMethod.Get, summaryA, HttpStatusCode.Unauthorized);
        await unrelatedCoordinator.Send(HttpMethod.Get, summaryA, HttpStatusCode.Forbidden);
        await a.Send(HttpMethod.Get, summaryB, HttpStatusCode.Forbidden);

        var farmOne = new ReceiptLineInput(orderA.Lines["11"].Id, "190000", "180000", "Short and bruised");
        var farmTwo = new ReceiptLineInput(orderA.Lines["12"].Id, "150000", "150000");
        var farmThree = new ReceiptLineInput(orderA.Lines["13"].Id, "140000", "130000", "Short and rejected");
        var receiptBodyA = new { lines = new[] { farmOne, farmTwo, farmThree } };
        var receiptPathA = orderA.Path + "/receipts";
        var missingDispatch = await a.Send(HttpMethod.Post, receiptPathA, HttpStatusCode.Conflict, receiptBodyA);
        Assert.Equal("dispatch_required", missingDispatch.Text("code"));
        await CheckAdvanceGate(api, orderA, "11", allowed: true);
        await CheckAdvanceGate(api, orderA, "12", allowed: false);

        var recordedAt = DateTime.UtcNow;
        var produceAdvance = Payment("Advance", "APPENDIX-A-PRODUCE", "4000.00", recordedAt, orderA.Lines["12"].Id);
        var producePayment = await coordinator.Send(HttpMethod.Post, orderA.Path + "/payments", HttpStatusCode.Created,
            produceAdvance);
        var produceReplay = await coordinator.Send(HttpMethod.Post, orderA.Path + "/payments", HttpStatusCode.OK,
            produceAdvance);
        Assert.Equal(producePayment.Text("paymentId"), produceReplay.Text("paymentId"));
        await coordinator.Send(HttpMethod.Post, orderA.Path + "/payments", HttpStatusCode.Conflict,
            produceAdvance with { Amount = "3999.00" });
        var crossOrder = await coordinator.Send(HttpMethod.Post, orderB.Path + "/payments", HttpStatusCode.Conflict,
            produceAdvance with { OrderLineId = orderB.Lines["12"].Id, Amount = "3000.00" });
        Assert.Equal("payment_reference_conflict", crossOrder.Text("code"));
        Assert.False(crossOrder.Body.TryGetProperty("paymentId", out _));
        await CheckAdvanceGate(api, orderA, "12", allowed: false);
        await coordinator.Send(HttpMethod.Post, orderA.Path + "/payments", HttpStatusCode.Created,
            produceAdvance with { Reference = "APPENDIX-A-PRODUCE-REMAINDER", Amount = "500.00" });
        await CheckAdvanceGate(api, orderA, "12", allowed: true);
        await coordinator.Send(HttpMethod.Post, orderA.Path + "/payments", HttpStatusCode.Created,
            Payment("Advance", "APPENDIX-A-FREIGHT", "750.00", recordedAt, orderA.Lines["13"].Id));
        await coordinator.Send(HttpMethod.Post, orderB.Path + "/payments", HttpStatusCode.Created,
            Payment("Advance", "APPENDIX-B-PRODUCE", "3000.00", recordedAt, orderB.Lines["12"].Id));
        var advances = await a.Send(HttpMethod.Get, summaryA, HttpStatusCode.OK);
        Assert.Equal("5250.00", advances.Text("advancesPaidBdt"));
        Assert.False(advances.Body.GetProperty("receiptIssued").GetBoolean());
        Assert.DoesNotContain("APPENDIX-A-PRODUCE", advances.Body.GetRawText(), StringComparison.Ordinal);

        // Only the Logistics owner can record actual dispatch. Supply its facts through the fixture
        // for the already-confirmed lines and keep all settlement writes on the real command path.
        Assert.Equal(5, await api.Inspect(db => db.Database.ExecuteSqlRawAsync(
            "UPDATE FixtureBookings SET State='Dispatched' WHERE State='Reserved'")));
        var firstLineId = long.Parse(farmOne.OrderLineId, CultureInfo.InvariantCulture);
        Assert.Equal(1, await api.Inspect(db => db.Database.ExecuteSqlAsync($"""
            UPDATE FixtureBookings SET DispatchedG=195000 WHERE LineId={firstLineId}
            """)));
        var dispatched = await a.Send(HttpMethod.Get, summaryA, HttpStatusCode.OK);
        Assert.All(dispatched.Body.GetProperty("lines").EnumerateArray(),
            line => Assert.NotNull(line.GetProperty("dispatchedG").GetString()));

        var invalid = new { lines = new[] { farmOne with { AcceptedG = "190001" }, farmTwo, farmThree } };
        await a.Send(HttpMethod.Post, receiptPathA, HttpStatusCode.BadRequest, invalid);
        var missingReason = new { lines = new[] { farmOne with { DiscrepancyNote = null }, farmTwo, farmThree } };
        await a.Send(HttpMethod.Post, receiptPathA, HttpStatusCode.BadRequest, missingReason);
        var missingGrams = new
        {
            lines = new object[]
            {
                new { farmOne.OrderLineId, farmOne.DeliveredG, farmOne.DiscrepancyNote }, farmTwo, farmThree
            }
        };
        await a.Send(HttpMethod.Post, receiptPathA, HttpStatusCode.BadRequest, missingGrams);

        var submission = Guid.NewGuid();
        var evidence = api.Services.GetRequiredService<FixtureSettlementEvidence>();
        evidence.RejectAppends = true;
        try
        {
            var rejected = await a.Send(HttpMethod.Post, receiptPathA, HttpStatusCode.Conflict, receiptBodyA, key: submission);
            Assert.Equal("fixture_received_rejected", rejected.Text("code"));
        }
        finally
        {
            evidence.RejectAppends = false;
        }
        var rolledBack = await a.Send(HttpMethod.Get, summaryA, HttpStatusCode.OK);
        Assert.False(rolledBack.Body.GetProperty("receiptIssued").GetBoolean());
        Assert.Equal(0, await CountReceived(api));

        var issueA = await a.Send(HttpMethod.Post, receiptPathA, HttpStatusCode.Created, receiptBodyA, key: submission);
        var savedA = receiptPathA + "/" + issueA.Text("receiptId");
        var replayA = await a.Send(HttpMethod.Post, receiptPathA, HttpStatusCode.OK,
            new { lines = new[] { farmThree, farmOne, farmTwo } }, key: submission);
        Assert.Equal(issueA.Text("receiptId"), replayA.Text("receiptId"));
        var reusedKey = await a.Send(HttpMethod.Post, receiptPathA, HttpStatusCode.Conflict,
            new { lines = new[] { farmOne with { DiscrepancyNote = "Different evidence" }, farmTwo, farmThree } }, key: submission);
        Assert.Equal("idempotency_conflict", reusedKey.Text("code"));
        await a.Send(HttpMethod.Post, receiptPathA, HttpStatusCode.Conflict, receiptBodyA);
        await b.Send(HttpMethod.Get, savedA, HttpStatusCode.Forbidden);
        await b.Send(HttpMethod.Get, savedA + "/exports/csv", HttpStatusCode.Forbidden);

        var storedA = await a.Send(HttpMethod.Get, savedA, HttpStatusCode.OK);
        Assert.Equal("43250.00", storedA.Text("dueAtIssue"));
        Assert.Equal("0.00", storedA.Text("creditAtIssue"));
        Assert.Equal("48500.00", storedA.Text("invoiceTotal"));
        var recordedFarmOne = storedA.Body.GetProperty("lines").EnumerateArray()
            .Single(line => line.GetProperty("orderLineId").GetString() == farmOne.OrderLineId);
        Assert.Equal("195000", recordedFarmOne.GetProperty("dispatchedG").GetString());
        Assert.Equal("5000", recordedFarmOne.GetProperty("shortG").GetString());
        Assert.Equal("10000", recordedFarmOne.GetProperty("rejectedG").GetString());
        var csv = await a.ReadDocument(savedA + "/exports/csv", "text/csv", download: true);
        var html = await a.ReadDocument(savedA + "/exports/html", "text/html", download: false);
        Assert.Contains("43250.00", csv, StringComparison.Ordinal);
        Assert.Contains("43250.00", html.Replace(",", ""), StringComparison.Ordinal);

        var issueB = await b.Send(HttpMethod.Post, orderB.Path + "/receipts", HttpStatusCode.Created, new
        {
            lines = orderB.Lines.Values.Select(line => new ReceiptLineInput(line.Id, line.NetG, line.NetG)).ToArray()
        });
        var savedB = await b.Send(HttpMethod.Get, orderB.Path + "/receipts/" + issueB.Text("receiptId"), HttpStatusCode.OK);
        Assert.Equal("28800.00", savedB.Text("dueAtIssue"));
        Assert.Equal("31800.00", savedB.Text("invoiceTotal"));
        Assert.Equal("Completed", await api.Inspect(db => db.Set<SalesPlan>().Select(plan => plan.State).SingleAsync()));
        Assert.Equal(5, await CountReceived(api));

        await coordinator.Send(HttpMethod.Post, orderA.Path + "/payments", HttpStatusCode.Created,
            Payment("Delivery", "APPENDIX-A-FINAL", "43250.00", DateTime.UtcNow));
        var paid = await a.Send(HttpMethod.Get, summaryA, HttpStatusCode.OK);
        Assert.Equal("0.00", paid.Text("balanceDueBdt"));
        Assert.Equal(csv, await coordinator.ReadDocument(savedA + "/exports/csv", "text/csv", download: true));
        Assert.Equal(html, await coordinator.ReadDocument(savedA + "/exports/html", "text/html", download: false));

        var disputePath = orderA.Path + "/disputes";
        var issue = await a.Send(HttpMethod.Post, disputePath, HttpStatusCode.Created,
            new { receiptId = issueA.Text("receiptId"), orderLineId = farmOne.OrderLineId, reason = "Some crates arrived damaged" });
        await b.Send(HttpMethod.Get, disputePath, HttpStatusCode.Forbidden);
        var resolution = disputePath + "/" + issue.Text("disputeId") + "/resolve";
        var decision = new { decision = "Reviewed the buyer's evidence" };
        await coordinator.Send(HttpMethod.Post, resolution, HttpStatusCode.PreconditionFailed, decision,
            etag: "\"AAAAAAAAAAA=\"");
        await coordinator.Send(HttpMethod.Post, resolution, HttpStatusCode.OK, decision, etag: issue.RequiredTag);
        var disputes = await a.Send(HttpMethod.Get, disputePath, HttpStatusCode.OK);
        var resolved = Assert.Single(disputes.Body.GetProperty("items").EnumerateArray());
        Assert.Equal("Resolved", resolved.GetProperty("status").GetString());
        Assert.Equal(decision.decision, resolved.GetProperty("decision").GetString());
    }

    [Fact]
    public Task Final_cancellation_records_prior_advances_and_only_refunds_the_available_credit() =>
        VerifyCancellation(null);

    [SqlServerFact]
    public Task Concurrent_refunds_on_SQL_Server_cannot_spend_the_same_cancellation_credit() =>
        VerifyCancellation(Environment.GetEnvironmentVariable(IsolatedSqlServer.Variable));

    private static async Task VerifyCancellation(string? sqlServer)
    {
        await using var api = new SalesApi(sqlServer, useRealSettlement: true);
        await api.Initialize();
        using var coordinator = await api.Browser("coordinator");
        using var a = await api.Browser("buyer-a");
        using var b = await api.Browser("buyer-b");
        var confirmation = await Confirm(coordinator, a, b);
        var orderA = await ReadOrder(a, confirmation, "101");
        await coordinator.Send(HttpMethod.Post, orderA.Path + "/payments", HttpStatusCode.Created,
            Payment("Advance", "CANCEL-APPENDIX-A-PRODUCE", "4500.00", DateTime.UtcNow, orderA.Lines["12"].Id));

        var planPath = "plans/" + orderA.PlanId;
        var plan = await coordinator.Send(HttpMethod.Get, planPath, HttpStatusCode.OK);
        var cancelled = await coordinator.Send(HttpMethod.Post, planPath + "/cancel", HttpStatusCode.OK,
            new { reason = "Cancelled before collection" }, etag: plan.RequiredTag);
        Assert.Equal("Cancelled", cancelled.Text("state"));
        var summaryPath = orderA.Path + "/settlement";
        var unpaid = await a.Send(HttpMethod.Get, summaryPath, HttpStatusCode.OK);
        Assert.Equal("4500.00", unpaid.Text("refundableCreditBdt"));

        var refund = Payment("Refund", "CANCEL-APPENDIX-A-REFUND", "4000.00", DateTime.UtcNow);
        var competingRefund = refund with { Reference = "CANCEL-APPENDIX-A-REFUND-2" };
        var paymentPath = orderA.Path + "/payments";
        SalesReply rejected;
        if (sqlServer is null)
        {
            // The relational SQLite fixture shares one connection, so run the two commands in sequence.
            await coordinator.Send(HttpMethod.Post, paymentPath, HttpStatusCode.Created, refund);
            rejected = await coordinator.Send(HttpMethod.Post, paymentPath, HttpStatusCode.Conflict, competingRefund);
        }
        else
        {
            using var secondCoordinator = await api.Browser("coordinator");
            var results = await Task.WhenAll(
                coordinator.Send(HttpMethod.Post, paymentPath, HttpStatusCode.Created, refund,
                    alternative: HttpStatusCode.Conflict),
                secondCoordinator.Send(HttpMethod.Post, paymentPath, HttpStatusCode.Created, competingRefund,
                    alternative: HttpStatusCode.Conflict));
            Assert.Single(results, result => result.Status == HttpStatusCode.Created);
            rejected = Assert.Single(results, result => result.Status == HttpStatusCode.Conflict);
            refund = results[0].Status == HttpStatusCode.Created ? refund : competingRefund;
        }
        Assert.Equal("insufficient_credit", rejected.Text("code"));
        await coordinator.Send(HttpMethod.Post, paymentPath, HttpStatusCode.OK, refund);
        var paid = await a.Send(HttpMethod.Get, summaryPath, HttpStatusCode.OK);
        Assert.Equal("500.00", paid.Text("refundableCreditBdt"));
        Assert.Equal(0, await CountReceived(api));
    }

    private static async Task<SalesReply> Confirm(SalesBrowser coordinator, SalesBrowser a, SalesBrowser b)
    {
        var draft = await SalesWorkflowTests.CreateDraft(coordinator);
        var quoted = await SalesWorkflowTests.Issue(coordinator, draft);
        await SalesWorkflowTests.Accept(quoted, a, b);
        return await SalesWorkflowTests.Confirm(coordinator, quoted, Guid.NewGuid(), HttpStatusCode.Created);
    }

    private static async Task<OrderInfo> ReadOrder(SalesBrowser buyer, SalesReply confirmation, string requestId)
    {
        var item = confirmation.Body.GetProperty("orders").EnumerateArray()
            .Single(o => o.GetProperty("requestId").GetString() == requestId);
        var path = "orders/" + item.GetProperty("orderId").GetString();
        var order = await buyer.Send(HttpMethod.Get, path, HttpStatusCode.OK);
        var lines = order.Body.GetProperty("lines").EnumerateArray().ToDictionary(
            line => line.GetProperty("lotId").GetString()!,
            line => new SourceLine(line.GetProperty("orderLineId").GetString()!, line.GetProperty("netG").GetString()!));
        return new(path, order.Text("planId"), lines);
    }

    private static Task<int> CountReceived(SalesApi api) => api.Inspect(db =>
        db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM FixtureBookings WHERE State='Received'").SingleAsync());

    private static async Task CheckAdvanceGate(SalesApi api, OrderInfo order, string lotId, bool allowed)
    {
        await using var services = api.Services.CreateAsyncScope();
        var scope = services.ServiceProvider.GetRequiredService<SalesScope>();
        var gate = services.ServiceProvider.GetRequiredService<IAdvanceGate>();
        await using var transaction = await scope.Db.Database.BeginTransactionAsync();
        await scope.LockPlan(long.Parse(order.PlanId, CultureInfo.InvariantCulture), default);
        var lineId = long.Parse(order.Lines[lotId].Id, CultureInfo.InvariantCulture);
        if (allowed)
            await gate.EnsureCollectableAsync(scope, lineId, default);
        else
        {
            var error = await Assert.ThrowsAsync<SalesError>(() => gate.EnsureCollectableAsync(scope, lineId, default));
            Assert.Equal("advance_required", error.Code);
        }
        await transaction.CommitAsync();
    }

    private static PaymentEvidence Payment(string kind, string reference, string amount, DateTime occurredAtUtc,
        string? orderLineId = null) => new(kind, "Cash", reference, amount, occurredAtUtc, orderLineId);

    private sealed record PaymentEvidence(string Kind, string Method, string Reference, string Amount, DateTime OccurredAtUtc,
        string? OrderLineId);
    private sealed record ReceiptLineInput(string OrderLineId, string DeliveredG, string AcceptedG, string? DiscrepancyNote = null);
    private sealed record SourceLine(string Id, string NetG);
    private sealed record OrderInfo(string Path, string PlanId, IReadOnlyDictionary<string, SourceLine> Lines);
}
