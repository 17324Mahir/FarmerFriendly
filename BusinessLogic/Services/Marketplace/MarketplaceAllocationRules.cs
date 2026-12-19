using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Marketplace
{
    internal static class MarketplaceAllocationRules
    {
        internal static Dictionary<long, AllocationSource> Sources(
            IReadOnlyList<SalesOrder> orders,
            long[] lineIds)
        {
            if (lineIds.Any(id => id <= 0) ||
                lineIds.Distinct().Count() != lineIds.Length)
            {
                throw Conflict(
                    "invalid_booking",
                    "Order-line IDs must be positive and distinct.");
            }

            var wanted = lineIds.ToHashSet();
            var sources = new Dictionary<long, AllocationSource>();

            foreach (var order in orders)
            {
                var quote = order.QuoteVersion;

                if (quote.Id != order.QuoteVersionId ||
                    order.Plan.Id != order.PlanId ||
                    quote.PlanRequestId != order.PlanRequestId ||
                    quote.PlanRequest.PlanId != order.PlanId ||
                    quote.PlanRequest.RequestId != order.RequestId ||
                    quote.BuyerId != order.BuyerId ||
                    quote.Acceptance?.AcceptedBy != order.BuyerId ||
                    !order.Lines
                        .Select(line => line.QuoteLineId)
                        .OrderBy(id => id)
                        .SequenceEqual(
                            quote.Lines
                                .Select(line => line.Id)
                                .OrderBy(id => id)))
                {
                    throw Conflict(
                        "invalid_booking",
                        "The order does not match its accepted quote.");
                }

                foreach (var line in order.Lines.Where(
                    line => wanted.Contains(line.Id)))
                {
                    if (line.OrderId != order.Id ||
                        line.QuoteVersionId != quote.Id ||
                        line.QuoteLineId != line.QuoteLine.Id ||
                        line.QuoteLine.QuoteVersionId != quote.Id ||
                        line.QuoteLine.LotId <= 0 ||
                        line.QuoteLine.NetG <= 0)
                    {
                        throw Conflict(
                            "invalid_booking",
                            "An order line has an invalid accepted source.");
                    }

                    sources.Add(
                        line.Id,
                        new AllocationSource(order, line));
                }
            }

            if (sources.Count != lineIds.Length)
            {
                throw Conflict(
                    "invalid_booking",
                    "One or more order lines do not exist.");
            }

            return sources;
        }

        internal static void RequireAllocation(
            LotAllocation allocation,
            AllocationSource source)
        {
            if (allocation.OrderLineId != source.Line.Id ||
                allocation.LotId != source.QuoteLine.LotId ||
                allocation.AllocatedG != source.QuoteLine.NetG)
            {
                throw Conflict(
                    "allocation_conflict",
                    "The allocation differs from the accepted source.");
            }
        }

        internal static void RequireCurrentRequest(
            BuyerRequest request,
            SalesOrder order)
        {
            var quote = order.QuoteVersion;

            if (request.Id != order.RequestId ||
                request.BuyerId != order.BuyerId ||
                request.CooperativeId != order.Plan.CooperativeId ||
                request.AssignedCoordinatorId != order.Plan.CoordinatorId ||
                request.Revision != quote.RequestRevision ||
                request.Destination != quote.Destination ||
                request.DeliveryStartUtc != quote.DeliveryStartUtc ||
                request.DeliveryEndUtc != quote.DeliveryEndUtc ||
                request.RequestedG != Total(
                    order.Lines.Select(line => line.QuoteLine.NetG)) ||
                order.Lines.Any(line =>
                    line.QuoteLine.CropId != request.CropId ||
                    line.QuoteLine.GradeId != request.GradeId))
            {
                throw Conflict(
                    "quote_superseded",
                    "The request differs from its accepted quote.");
            }
        }

        internal static void RequireCurrentLot(
            Lot lot,
            AllocationSource source)
        {
            var accepted = source.QuoteLine;

            if (lot.PublicationState != "Published" ||
                lot.CooperativeId != source.Order.Plan.CooperativeId ||
                lot.FarmerId != accepted.FarmerId ||
                lot.CropId != accepted.CropId ||
                lot.GradeId != accepted.GradeId ||
                lot.OfferRevision != accepted.OfferRevision ||
                lot.PricePerKg != accepted.PricePerKgBdt ||
                lot.PaymentTerm != accepted.TermCode ||
                lot.AdvancePercent != accepted.ProduceAdvancePct ||
                lot.PickupPoint != accepted.PickupPoint ||
                lot.PickupStartUtc != accepted.PickupStartUtc ||
                lot.PickupEndUtc != accepted.PickupEndUtc ||
                lot.PackingDetails != accepted.PackingDetails)
            {
                throw Conflict(
                    "quote_superseded",
                    "The lot differs from its accepted quote.");
            }
        }

        internal static long Total(IEnumerable<long> quantities)
        {
            long result = 0;

            try
            {
                foreach (var quantity in quantities)
                {
                    result = checked(result + quantity);
                }
            }
            catch (OverflowException)
            {
                throw Conflict(
                    "quantity_overflow",
                    "The combined quantity exceeds the supported range.");
            }

            return result;
        }

        internal static long RestoredBalance(Lot lot, long grams)
        {
            if (grams < 0 || lot.AvailableG < 0)
            {
                throw Conflict(
                    "allocation_conflict",
                    "An inventory balance is invalid.");
            }

            return Total(new[] { lot.AvailableG, grams });
        }

        internal static DateTime Now()
        {
            var now = DateTime.UtcNow;

            return new DateTime(
                now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond,
                DateTimeKind.Utc);
        }

        internal static CommandException Conflict(
            string code,
            string message)
        {
            return new CommandException(409, code, message);
        }
    }

    internal class AllocationSource
    {
        internal AllocationSource(SalesOrder order, OrderLine line)
        {
            Order = order;
            Line = line;
        }

        internal SalesOrder Order { get; }

        internal OrderLine Line { get; }

        internal QuoteLine QuoteLine => Line.QuoteLine;
    }
}