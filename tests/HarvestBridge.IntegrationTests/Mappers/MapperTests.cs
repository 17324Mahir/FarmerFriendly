using System.Text.Json;
using HarvestBridge.BLL.Mappers;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.DAL.Model;

namespace HarvestBridge.IntegrationTests.Mappers;

public sealed class MapperTests
{
    [Fact]
    public void Identity_mapper_projects_only_the_account_summary()
    {
        var user = new ApplicationUser
        {
            Id = 17,
            DisplayName = "Farmer One",
            Email = "farmer@example.test",
            IsActive = true
        };

        var mapped = IdentityMapper.ToAccountSummary(user, ParticipantRoles.Farmer);

        Assert.Equal(17, mapped.Id);
        Assert.Equal("Farmer One", mapped.DisplayName);
        Assert.Equal(ParticipantRoles.Farmer, mapped.Role);
    }

    [Fact]
    public void Marketplace_public_lot_mapping_does_not_expose_the_pickup_point()
    {
        var crop = new Crop { Id = 3, Name = "Rice" };
        var lot = new Lot
        {
            Id = 11,
            CropId = crop.Id,
            GradeId = 5,
            PickupPoint = "Private farm gate",
            Grade = new Grade { Id = 5, CropId = crop.Id, Code = "A", Crop = crop },
            Farmer = new ApplicationUser { Id = 9, DisplayName = "Farm One" }
        };

        var mapped = MarketplaceMapper.ToLotSummary(lot);
        var json = JsonSerializer.Serialize(mapped, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal("Rice", mapped.CropName);
        Assert.DoesNotContain("Private farm gate", json);
        Assert.DoesNotContain("pickupPoint", json);
    }

    [Fact]
    public void Sales_mapper_preserves_quote_totals_and_storage_details()
    {
        var quote = new QuoteVersion
        {
            Id = 31,
            PlanRequest = new PlanRequest { RequestId = 12, PlanId = 8 },
            Lines =
            {
                new QuoteLine
                {
                    Id = 4,
                    LotId = 6,
                    ProduceValueBdt = 100m,
                    FreightShareBdt = 25m,
                    StorageFeeBdt = 5m,
                    AdvanceDueBdt = 50m,
                    StorageDays = { new QuoteStorageDay { BayDayId = 21, FeeBdt = 5m } }
                }
            }
        };

        var mapped = SalesMapper.ToQuoteVersion(quote);

        Assert.Equal(31, mapped.QuoteVersionId);
        Assert.Equal(12, mapped.RequestId);
        Assert.Equal(130m, mapped.TotalBdt);
        Assert.Equal(80m, mapped.ExpectedDeliveryBalanceBdt);
        Assert.Equal(21, mapped.Lines.Single().StorageDays.Single().BayDayId);
    }

    [Fact]
    public void Logistics_mapper_reports_capacity_from_the_trip_model()
    {
        var trip = new Trip
        {
            Id = 7,
            MaxGrossG = 1000,
            UsedGrossG = 250,
            MaxCrates = 20,
            UsedCrates = 4
        };

        var mapped = LogisticsMapper.ToTripView(trip, "\"etag\"");

        Assert.Equal(750, mapped.FreeGrossG);
        Assert.Equal(16, mapped.FreeCrates);
        Assert.Equal("\"etag\"", mapped.Etag);
    }

    [Fact]
    public void Tracking_mapper_keeps_unavailable_response_free_of_coordinates()
    {
        var json = JsonSerializer.Serialize(
            TrackingMapper.Unavailable(),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal("{\"available\":false}", json);
    }

    [Fact]
    public void Settlement_mapper_keeps_buyer_summary_free_of_payment_details()
    {
        var payment = new Payment
        {
            Id = 19,
            OrderLineId = 2,
            Kind = "Advance",
            Amount = 30m,
            Reference = "private-reference"
        };

        var mapped = SettlementMapper.ToSummary(
            1, null, false, 30m, null, 0m,
            [new SettlementLine(2, 4, 5, 600, "Advance", 2m, 30m, 10m, 0m)],
            new Dictionary<long, long>(),
            [payment],
            includePayments: false);
        var json = JsonSerializer.Serialize(mapped, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(30m, mapped.Lines.Single().AdvancePaidBdt);
        Assert.Null(mapped.Payments);
        Assert.DoesNotContain("private-reference", json);
    }
}
