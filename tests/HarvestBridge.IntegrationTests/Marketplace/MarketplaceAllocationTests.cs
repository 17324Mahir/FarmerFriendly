using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    public class MarketplaceAllocationTests
    {
        private static readonly CancellationToken Ct = CancellationToken.None;

        [Fact]
        public async Task Two_requests_share_one_lot_without_double_subtraction_on_replay()
        {
            await using var fixture =
                await MarketplaceAllocationFixture.CreateAsync();

            var versionBefore = await fixture.Db.Lots.AsNoTracking()
                .Select(lot => lot.Version).SingleAsync();

            await fixture.RunAsync(async unit =>
            {
                await unit.Scope.LockPlan(fixture.FirstPlanId, Ct);
                await LockBooking(fixture, unit);
                await unit.Market.ReserveLotsAsync(
                    unit.Scope, fixture.Bookings, Ct);
                await unit.Market.ReserveLotsAsync(
                    unit.Scope, fixture.Bookings, Ct);
                await unit.Market.FulfilRequestsAsync(
                    unit.Scope, fixture.Bookings, Ct);
                await unit.Market.FulfilRequestsAsync(
                    unit.Scope, fixture.Bookings, Ct);
            });

            var lot = await fixture.Db.Lots.AsNoTracking().SingleAsync();
            Assert.Equal(150000L, lot.AvailableG);
            Assert.Equal(1, lot.OfferRevision);
            Assert.NotEqual(
                Convert.ToBase64String(versionBefore),
                Convert.ToBase64String(lot.Version));
            Assert.Equal(2, await fixture.Db.LotAllocations.CountAsync());

            Assert.All(
                await fixture.Db.LotAllocations.AsNoTracking().ToListAsync(),
                allocation => Assert.Equal("Reserved", allocation.State));

            Assert.All(
                await fixture.Db.Requests.AsNoTracking().ToListAsync(),
                request =>
                {
                    Assert.Equal("Fulfilled", request.Status);
                    Assert.Equal(1, request.Revision);
                    Assert.Equal(8, request.Version.Length);
                });
        }

        [Fact]
        public async Task Combined_demand_must_fit_before_any_source_is_reserved()
        {
            await using var fixture =
                await MarketplaceAllocationFixture.CreateAsync(250000, 200000);

            var error = await Assert.ThrowsAnyAsync<CommandException>(
                () => fixture.RunAsync(async unit =>
                {
                    await unit.Scope.LockPlan(fixture.FirstPlanId, Ct);
                    await LockBooking(fixture, unit);
                    await unit.Market.ReserveLotsAsync(
                        unit.Scope, fixture.Bookings, Ct);
                }));

            Assert.Equal("stock_unavailable", error.Code);
            await AssertUnbooked(fixture);
        }

        [Fact]
        public async Task A_later_failure_rolls_back_orders_stock_allocations_and_fulfilment_together()
        {
            await using var fixture =
                await MarketplaceAllocationFixture.CreateAsync(
                    createOrders: false);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.RunAsync(async unit =>
                {
                    await unit.Scope.LockPlan(fixture.FirstPlanId, Ct);
                    await fixture.PersistOrdersAsync();
                    await LockBooking(fixture, unit);
                    await unit.Market.ReserveLotsAsync(
                        unit.Scope, fixture.Bookings, Ct);
                    await unit.Market.FulfilRequestsAsync(
                        unit.Scope, fixture.Bookings, Ct);

                    throw new InvalidOperationException(
                        "Synthetic later-module failure.");
                }));

            await AssertUnbooked(fixture);
            Assert.Empty(await fixture.Db.Set<SalesOrder>().ToListAsync());
            Assert.Empty(await fixture.Db.Set<OrderLine>().ToListAsync());
        }

        [Theory]
        [InlineData("lot")]
        [InlineData("grams")]
        [InlineData("line")]
        public async Task Booking_payload_must_match_the_persisted_accepted_source(
            string changed)
        {
            await using var fixture =
                await MarketplaceAllocationFixture.CreateAsync();

            var first = fixture.Bookings[0];
            var source = first.Lines[0];
            var wrong = changed switch
            {
                "lot" => source with { LotId = source.LotId + 1000 },
                "grams" => source with { NetG = source.NetG + 1 },
                _ => source with
                {
                    OrderLineId =
                        fixture.Bookings[1].Lines[0].OrderLineId
                }
            };

            var payload = new[]
            {
                first with { Lines = new[] { wrong } },
                fixture.Bookings[1]
            };

            var error = await Assert.ThrowsAnyAsync<CommandException>(
                () => fixture.RunAsync(async unit =>
                {
                    await unit.Scope.LockPlan(fixture.FirstPlanId, Ct);
                    await LockBooking(fixture, unit);
                    await unit.Market.ReserveLotsAsync(
                        unit.Scope, payload, Ct);
                }));

            Assert.Equal("invalid_booking", error.Code);
            await AssertUnbooked(fixture);
        }

        [Fact]
        public async Task Allocation_foreign_key_rejects_an_unknown_order_line()
        {
            await using var fixture =
                await MarketplaceAllocationFixture.CreateAsync();

            await Assert.ThrowsAsync<DbUpdateException>(
                () => fixture.RunAsync(async unit =>
                {
                    unit.Db.LotAllocations.Add(new LotAllocation
                    {
                        OrderLineId = 9000000,
                        LotId = fixture.LotId,
                        AllocatedG = 1,
                        State = "Reserved",
                        UpdatedAtUtc = MarketplaceAllocationFixture.At(2)
                    });

                    await unit.Db.SaveChangesAsync();
                }));

            await AssertUnbooked(fixture);
        }

        [Fact]
        public async Task Repeated_release_restores_withdrawn_balance_once_and_keeps_requests_fulfilled()
        {
            await using var fixture =
                await MarketplaceAllocationFixture.CreateAsync();
            await fixture.BookAsync();

            await fixture.RunAsync(async unit =>
            {
                var lot = await unit.Db.Lots.SingleAsync();
                lot.PublicationState = "Withdrawn";
                await unit.Db.SaveChangesAsync();
            });

            var lineIds = fixture.Bookings.SelectMany(order => order.Lines)
                .Select(line => line.OrderLineId).ToArray();
            long restored = -1;
            long replay = -1;

            await fixture.RunAsync(async unit =>
            {
                await unit.Scope.LockPlan(fixture.FirstPlanId, Ct);
                await unit.Market.LockStockForReleaseAsync(
                    unit.Scope, lineIds, Ct);

                restored = await unit.Market.ReleaseUnusedStockAsync(
                    unit.Scope, lineIds, Ct);

                replay = await unit.Market.ReleaseUnusedStockAsync(
                    unit.Scope, lineIds, Ct);
            });

            Assert.Equal(250000L, restored);
            Assert.Equal(0L, replay);

            var releasedLot =
                await fixture.Db.Lots.AsNoTracking().SingleAsync();
            Assert.Equal(400000L, releasedLot.AvailableG);
            Assert.Equal("Withdrawn", releasedLot.PublicationState);

            Assert.All(
                await fixture.Db.LotAllocations.AsNoTracking().ToListAsync(),
                allocation => Assert.Equal("Released", allocation.State));

            Assert.All(
                await fixture.Db.Requests.AsNoTracking().ToListAsync(),
                request => Assert.Equal("Fulfilled", request.Status));
        }

        [Fact]
        public async Task Dispatch_evidence_blocks_release_even_while_plan_still_says_confirmed()
        {
            await using var fixture =
                await MarketplaceAllocationFixture.CreateAsync();
            await fixture.BookAsync();

            var lineId = fixture.Bookings[0].Lines[0].OrderLineId;
            fixture.Logistics.Milestones.Add(new OrderMilestone(
                lineId, "Dispatched", MarketplaceAllocationFixture.At(13)));

            var error = await Assert.ThrowsAnyAsync<CommandException>(
                () => fixture.RunAsync(async unit =>
                {
                    await unit.Scope.LockPlan(fixture.FirstPlanId, Ct);
                    await unit.Market.LockStockForReleaseAsync(
                        unit.Scope, new[] { lineId }, Ct);
                    await unit.Market.ReleaseUnusedStockAsync(
                        unit.Scope, new[] { lineId }, Ct);
                }));

            Assert.Equal("already_dispatched", error.Code);
            Assert.Equal(150000L,
                await fixture.Db.Lots.Select(lot => lot.AvailableG).SingleAsync());

            Assert.Equal("Reserved",
                await fixture.Db.LotAllocations
                    .Where(allocation => allocation.OrderLineId == lineId)
                    .Select(allocation => allocation.State).SingleAsync());
        }

        [Fact]
        public async Task Custody_requires_an_evidence_adapter()
        {
            await using var fixture =
                await MarketplaceAllocationFixture.CreateAsync(
                    includeEvidence: false);
            await fixture.BookAsync();

            var ids = new[]
            {
                fixture.Bookings[0].Lines[0].OrderLineId
            };

            var error = await Assert.ThrowsAnyAsync<CommandException>(
                () => fixture.RunAsync(unit =>
                    unit.Custody.MarkCollectedAsync(
                        unit.Scope, fixture.FirstPlanId, ids, Ct)));

            Assert.Equal(503, error.Status);
            Assert.Equal("module_unavailable", error.Code);
            Assert.Equal(150000L,
                await fixture.Db.Lots.Select(lot => lot.AvailableG).SingleAsync());
        }

        [Fact]
        public async Task Verified_collection_and_full_predispatch_return_restore_stock_only_once()
        {
            await using var fixture =
                await MarketplaceAllocationFixture.CreateAsync();
            await fixture.BookAsync();

            var source = fixture.Bookings[0].Lines[0];
            var ids = new[] { source.OrderLineId };
            fixture.Evidence.Records[source.OrderLineId] = fixture.Facts(0);

            await fixture.RunAsync(async unit =>
            {
                await unit.Custody.MarkCollectedAsync(
                    unit.Scope, fixture.FirstPlanId, ids, Ct);
                await unit.Custody.MarkCollectedAsync(
                    unit.Scope, fixture.FirstPlanId, ids, Ct);
            });

            Assert.Equal(150000L,
                await fixture.Db.Lots.Select(lot => lot.AvailableG).SingleAsync());

            var release = await Assert.ThrowsAnyAsync<CommandException>(
                () => fixture.RunAsync(async unit =>
                {
                    await unit.Scope.LockPlan(fixture.FirstPlanId, Ct);
                    await unit.Market.LockStockForReleaseAsync(
                        unit.Scope, ids, Ct);
                    await unit.Market.ReleaseUnusedStockAsync(
                        unit.Scope, ids, Ct);
                }));
            Assert.Equal("custody_outstanding", release.Code);

            fixture.Evidence.Records[source.OrderLineId] =
                fixture.Facts(0, source.NetG / 2);

            var partial = await Assert.ThrowsAnyAsync<CommandException>(
                () => fixture.RunAsync(async unit =>
                    await unit.Custody.ReturnToFarmerAsync(
                        unit.Scope, fixture.FirstPlanId, ids, Ct)));
            Assert.Equal("custody_evidence_required", partial.Code);

            fixture.Evidence.Records[source.OrderLineId] =
                fixture.Facts(0, source.NetG, dispatched: true);

            var dispatched = await Assert.ThrowsAnyAsync<CommandException>(
                () => fixture.RunAsync(async unit =>
                    await unit.Custody.ReturnToFarmerAsync(
                        unit.Scope, fixture.FirstPlanId, ids, Ct)));
            Assert.Equal("already_dispatched", dispatched.Code);

            fixture.Evidence.Records[source.OrderLineId] =
                fixture.Facts(0, source.NetG);

            long restored = -1;
            long replay = -1;

            await fixture.RunAsync(async unit =>
            {
                restored = await unit.Custody.ReturnToFarmerAsync(
                    unit.Scope, fixture.FirstPlanId, ids, Ct);
                replay = await unit.Custody.ReturnToFarmerAsync(
                    unit.Scope, fixture.FirstPlanId, ids, Ct);
            });

            Assert.Equal(source.NetG, restored);
            Assert.Equal(0L, replay);

            Assert.Equal(300000L,
                await fixture.Db.Lots.Select(lot => lot.AvailableG).SingleAsync());

            Assert.Equal("Returned",
                await fixture.Db.LotAllocations
                    .Where(allocation =>
                        allocation.OrderLineId == source.OrderLineId)
                    .Select(allocation => allocation.State).SingleAsync());

            Assert.All(
                await fixture.Db.Requests.AsNoTracking().ToListAsync(),
                request => Assert.Equal("Fulfilled", request.Status));
        }

        [Fact]
        public async Task Returning_a_higher_lot_subset_allows_full_plan_cancellation_in_the_same_transaction()
        {
            await using var fixture =
                await MarketplaceAllocationFixture.CreateAsync(
                    separateLots: true);
            await fixture.BookAsync();

            var index = fixture.LotIds[0] > fixture.LotIds[1] ? 0 : 1;
            var source = fixture.Bookings[index].Lines[0];
            var ids = new[] { source.OrderLineId };

            fixture.Evidence.Records[source.OrderLineId] =
                fixture.Facts(index);

            await fixture.RunAsync(async unit =>
            {
                await unit.Custody.LockSourcesAsync(
                    unit.Scope, fixture.FirstPlanId, ids, Ct);
                await unit.Custody.MarkCollectedAsync(
                    unit.Scope, fixture.FirstPlanId, ids, Ct);

                var plan = await unit.Scope.LockPlan(fixture.FirstPlanId, Ct);
                plan.State = "CancelPending";
                await unit.Db.SaveChangesAsync();
            });

            fixture.Evidence.Records[source.OrderLineId] =
                fixture.Facts(index, source.NetG);

            var allLineIds = fixture.Bookings.SelectMany(order => order.Lines)
                .Select(line => line.OrderLineId).ToArray();

            await fixture.RunAsync(async unit =>
            {
                await unit.Custody.LockSourcesAsync(
                    unit.Scope, fixture.FirstPlanId, ids, Ct);

                Assert.Equal(source.NetG,
                    await unit.Custody.ReturnToFarmerAsync(
                        unit.Scope, fixture.FirstPlanId, ids, Ct));

                // Pending cancellation checks all plan lots again.
                await unit.Market.LockStockForReleaseAsync(
                    unit.Scope, allLineIds, Ct);

                Assert.Equal(
                    fixture.Bookings[1 - index].Lines[0].NetG,
                    await unit.Market.ReleaseUnusedStockAsync(
                        unit.Scope, allLineIds, Ct));
            });

            Assert.All(
                await fixture.Db.Lots.AsNoTracking().ToListAsync(),
                lot => Assert.Equal(400000L, lot.AvailableG));

            Assert.Equal("Returned",
                await fixture.Db.LotAllocations
                    .Where(allocation =>
                        allocation.OrderLineId == source.OrderLineId)
                    .Select(allocation => allocation.State).SingleAsync());

            Assert.All(
                await fixture.Db.Requests.AsNoTracking().ToListAsync(),
                request => Assert.Equal("Fulfilled", request.Status));
        }

        private static Task LockBooking(
            MarketplaceAllocationFixture fixture,
            AllocationUnit unit)
        {
            return unit.Market.LockRequestsAndLotsAsync(
                unit.Scope,
                fixture.Bookings.Select(order => order.RequestId).ToArray(),
                fixture.Bookings.SelectMany(order => order.Lines)
                    .Select(line => line.LotId).Distinct().ToArray(),
                Ct);
        }

        private static async Task AssertUnbooked(
            MarketplaceAllocationFixture fixture)
        {
            Assert.Equal(400000L,
                await fixture.Db.Lots.Select(lot => lot.AvailableG).SingleAsync());
            Assert.Empty(await fixture.Db.LotAllocations.ToListAsync());

            Assert.All(
                await fixture.Db.Requests.AsNoTracking().ToListAsync(),
                request => Assert.Equal("Open", request.Status));
        }
    }
}