using HarvestBridge.BLL;
using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HarvestBridge.IntegrationTests.Marketplace;

public class LotAllocationEditTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cannot_reclassify_stock_until_release_or_physical_return(bool collected)
    {
        await using var fixture = await MarketplaceAllocationFixture.CreateAsync(separateLots: true);
        await fixture.BookAsync();
        var db = fixture.Db;
        var source = fixture.Bookings[0].Lines[0];
        long[] ids = [source.OrderLineId];
        if (collected)
        {
            fixture.Evidence.Records[source.OrderLineId] = fixture.Facts(0);
            await fixture.RunAsync(unit =>
                unit.Custody.MarkCollectedAsync(unit.Scope, fixture.FirstPlanId, ids, default));
        }

        var lot = await db.Lots.AsNoTracking().SingleAsync(l => l.Id == source.LotId);
        var farmer = new CurrentActor(lot.FarmerId, lot.CooperativeId, "farmer", ParticipantRoles.Farmer);
        db.UserRoles.Add(new IdentityUserRole<int>
        {
            UserId = farmer.UserId,
            RoleId = await db.Roles.Where(r => r.Name == farmer.Role).Select(r => r.Id).SingleAsync()
        });
        await db.SaveChangesAsync();

        // Run the real owner command and its transaction against the allocation fixture.
        var services = new ServiceCollection().AddBusinessLogic(null);
        services.RemoveAll<IDbContextOptionsConfiguration<HarvestBridgeDbContext>>();
        services.AddDbContext<HarvestBridgeDbContext>(o => o.UseSqlite(db.Database.GetDbConnection()));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var lots = scope.ServiceProvider.GetRequiredService<ILotService>();
        Task<CommandResponse> Edit(Lot current, long gradeId, long? available = null) =>
            lots.EditAsync(current.Id, null, new EditLotDto
            {
                CropId = current.CropId, GradeId = gradeId, AvailableG = available ?? current.AvailableG,
                PricePerKg = 90m, PaymentTerm = current.PaymentTerm, PickupPoint = current.PickupPoint,
                PickupStartUtc = current.PickupStartUtc, PickupEndUtc = current.PickupEndUtc
            }, farmer, [], [MarketplaceHttp.Tag(current.Version)]);

        var alternate = await db.Grades.Where(g => g.CropId == lot.CropId && g.Id != lot.GradeId)
            .Select(g => g.Id).SingleAsync();
        var error = await Assert.ThrowsAsync<CommandException>(() => Edit(lot, alternate));
        Assert.Equal(409, error.Status);
        Assert.Equal("allocation_conflict", error.Code);
        var overflow = await Assert.ThrowsAsync<CommandException>(() => Edit(lot, lot.GradeId, long.MaxValue));
        Assert.Equal(409, overflow.Status);
        Assert.Equal("allocation_conflict", overflow.Code);
        Assert.Equal(200, (await Edit(lot, lot.GradeId)).Status);

        await fixture.RunAsync(async unit =>
        {
            if (collected)
            {
                fixture.Evidence.Records[source.OrderLineId] = fixture.Facts(0, source.NetG);
                await unit.Custody.ReturnToFarmerAsync(unit.Scope, fixture.FirstPlanId, ids, default);
            }
            else
            {
                await unit.Scope.LockPlan(fixture.FirstPlanId, default);
                await unit.Market.LockStockForReleaseAsync(unit.Scope, ids, default);
                await unit.Market.ReleaseUnusedStockAsync(unit.Scope, ids, default);
            }
        });

        var restored = await db.Lots.AsNoTracking().SingleAsync(l => l.Id == lot.Id);
        Assert.Equal(lot.GradeId, restored.GradeId);
        Assert.Equal(lot.AvailableG + source.NetG, restored.AvailableG);
        Assert.Equal(200, (await Edit(restored, alternate)).Status);
        Assert.Equal(alternate, await db.Lots.Where(l => l.Id == lot.Id).Select(l => l.GradeId).SingleAsync());
    }
}
