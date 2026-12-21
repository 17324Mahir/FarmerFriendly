using HarvestBridge.BLL.DTOs.Sales;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Mappers;

public static class SalesMapper
{
    public static ClaimRequestResponse ToClaimRequest(RequestFacts request) =>
        new(request.Id, request.Revision, request.AssignedCoordinatorId);

    public static PlanResponse ToPlan(SalesPlan plan) =>
        new(plan.Id, plan.TripId, plan.Round, plan.State);

    public static PlanSummaryResponse ToPlanSummary(SalesPlanSummary plan, string etag) =>
        new(plan.PlanId, plan.TripId, plan.Round, plan.State, etag);

    public static PlanDetailsResponse ToPlanDetails(
        long planId, long tripId, int round, string state, IEnumerable<PlanRequestSummary> requests) =>
        new(planId, tripId, round, state,
            requests.Select(request => new PlanRequestResponse(
                request.RequestId, request.QuoteVersionId, request.Accepted)).ToArray());

    public static QuoteHistoryResponse ToQuoteHistory(
        IEnumerable<QuoteVersion> quotes, string? nextCursor) =>
        new(quotes.Select(ToQuoteVersion).ToArray(), nextCursor);

    public static QuoteAcceptedResponse ToQuoteAccepted(long quoteVersionId, DateTime acceptedAtUtc) =>
        new(quoteVersionId, acceptedAtUtc);

    public static QuotesIssuedResponse ToQuotesIssued(
        long planId, int round, IEnumerable<QuoteVersion> quotes) =>
        new(planId, round, quotes.Select(quote =>
            new IssuedQuoteResponse(quote.PlanRequest.RequestId, quote.Id)).ToArray());

    public static QuoteVersionResponse ToQuoteVersion(QuoteVersion quote)
    {
        var lines = quote.Lines.OrderBy(line => line.LotId).ToArray();
        var produce = lines.Sum(line => line.ProduceValueBdt);
        var freight = lines.Sum(line => line.FreightShareBdt);
        var storage = lines.Sum(line => line.StorageFeeBdt);
        var advance = lines.Sum(line => line.AdvanceDueBdt);

        return new QuoteVersionResponse(
            quote.Id, quote.PlanRequest.RequestId, quote.PlanRequest.PlanId, quote.Round,
            quote.BuyerId, quote.RequestRevision, quote.TripId, quote.FareOfferId,
            quote.Destination, quote.DeliveryStartUtc, quote.DeliveryEndUtc, quote.TripDestination,
            quote.PickupFromUtc, quote.PickupToUtc, quote.DeliverFromUtc, quote.DeliverToUtc,
            quote.IssuedAtUtc, quote.Acceptance is not null, quote.Acceptance?.AcceptedAtUtc,
            lines.Select(ToQuoteLine).ToArray(), produce, freight, storage, advance,
            produce + freight + storage, produce + freight + storage - advance);
    }

    public static PlanConfirmedResponse ToPlanConfirmed(long planId, int round, IEnumerable<BookedOrder> orders) =>
        new(planId, round, orders.Select(order =>
            new ConfirmedOrderResponse(order.RequestId, order.OrderId)).ToArray());

    public static PlanCancelledResponse ToPlanCancelled(long planId, string state,
        ReleasedResources released) =>
        new(planId, state,
            new PlanReleasedResourcesResponse(
                released.NetG, released.TripGrossG, released.TripCrates, released.FreightBdt,
                released.BayDayGrossG, released.BayDayCrates),
            released.OutstandingLineIds);

    public static PlanResolutionResponse ToPlanResolution(SalesPlan plan, PlanEvent entry) =>
        new(plan.Id, entry.Id, plan.State, entry.AtUtc);

    public static OrdersPageResponse ToOrdersPage(
        IEnumerable<SalesOrderSummary> orders, string? nextCursor) =>
        new(orders.Select(order => new SalesOrderResponse(
            order.OrderId, order.PlanId, order.RequestId, order.BuyerId, order.QuoteVersionId,
            order.ConfirmedAtUtc, order.State)).ToArray(), nextCursor);

    public static OrderDetailsResponse ToOrderDetails(
        SalesOrder order, OrderProgress progress, IReadOnlyList<OrderMilestone> milestones)
    {
        var quote = order.QuoteVersion;
        return new OrderDetailsResponse(
            order.Id, order.PlanId, order.RequestId, order.BuyerId, order.QuoteVersionId,
            order.Plan.State, order.ConfirmedAtUtc, quote.Round, quote.TripId, quote.FareOfferId,
            quote.Destination, quote.DeliveryStartUtc, quote.DeliveryEndUtc, quote.TripDestination,
            quote.PickupFromUtc, quote.PickupToUtc, quote.DeliverFromUtc, quote.DeliverToUtc,
            order.Lines.OrderBy(line => line.Id).Select(ToOrderLine).ToArray(),
            new OrderSettlementResponse(progress.ReceiptIssued, progress.AdvancesPaidBdt,
                progress.BalanceDueBdt, progress.RefundableCreditBdt),
            milestones.Select(ToOrderMilestone).ToArray());
    }

    public static OrderMilestonesResponse ToOrderMilestones(
        long orderId, IReadOnlyList<OrderMilestone> milestones) =>
        new(orderId, milestones.Select(ToOrderMilestone).ToArray());

    private static QuoteLineResponse ToQuoteLine(QuoteLine line) =>
        new(line.Id, line.LotId, line.FarmerId, line.FarmLabel, line.CropId, line.GradeId,
            line.PickupPoint, line.PickupStartUtc, line.PickupEndUtc, line.PackingDetails,
            line.NetG, line.GrossG, line.Crates, line.PricePerKgBdt, line.TermCode,
            line.ProduceAdvancePct, line.ProduceValueBdt, line.FreightShareBdt,
            line.StorageFeeBdt, line.AdvanceDueBdt,
            line.StorageDays.OrderBy(day => day.Date).Select(day => new QuoteStorageDayResponse(
                day.BayDayId, day.BayId, day.Date, day.ProfileId, day.ProfileRevision,
                day.GrossG, day.Crates, day.FeeBdt)).ToArray());

    private static OrderLineResponse ToOrderLine(OrderLine item)
    {
        var line = item.QuoteLine;
        return new OrderLineResponse(
            item.Id, item.QuoteLineId, line.LotId, line.FarmerId, line.FarmLabel,
            line.CropId, line.GradeId, line.PickupPoint, line.PickupStartUtc,
            line.PickupEndUtc, line.PackingDetails, line.NetG, line.GrossG, line.Crates,
            line.TermCode, line.ProduceAdvancePct, line.PricePerKgBdt, line.ProduceValueBdt,
            line.FreightShareBdt, line.StorageFeeBdt, line.AdvanceDueBdt,
            line.StorageDays.OrderBy(day => day.Date).Select(day => new OrderStorageDayResponse(
                day.BayDayId, day.BayId, day.Date, day.ProfileId, day.ProfileRevision,
                day.GrossG, day.Crates, day.FeeBdt)).ToArray());
    }

    private static OrderMilestoneResponse ToOrderMilestone(OrderMilestone milestone) =>
        new(milestone.OrderLineId, milestone.Kind, milestone.AtUtc);
}
