using System.Globalization;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    public class HarvestLotBuilderTests
    {
        private static readonly DateTime StartUtc =
            new DateTime(2030, 1, 2, 4, 0, 0, DateTimeKind.Utc);

        [Theory]
        [InlineData("CashOnDelivery", null, true)]
        [InlineData("FreightOnlyAdvance", null, true)]
        [InlineData("ProduceAdvance", "0.01", true)]
        [InlineData("ProduceAdvance", "100.00", true)]
        [InlineData("ProduceAdvance", null, false)]
        [InlineData("ProduceAdvance", "0.00", false)]
        [InlineData("ProduceAdvance", "100.01", false)]
        [InlineData("ProduceAdvance", "0.001", false)]
        [InlineData("CashOnDelivery", "0.00", false)]
        [InlineData("FreightOnlyAdvance", "0.00", false)]
        [InlineData("UnknownTerm", null, false)]
        public void Payment_terms_must_follow_percentage_rules(
            string paymentTerm,
            string? percentageText,
            bool isValid)
        {
            decimal? percentage = percentageText == null
                ? null
                : decimal.Parse(
                    percentageText,
                    CultureInfo.InvariantCulture);

            var builder = CreateBuilder()
                .WithPayment(paymentTerm, percentage);

            if (!isValid)
            {
                AssertInvalid(builder);
                return;
            }

            var draft = builder.Build();

            Assert.Equal(paymentTerm, draft.PaymentTerm);
            Assert.Equal(percentage, draft.AdvancePercent);
        }

        [Theory]
        [InlineData("0.00", true)]
        [InlineData("99999999999999999.99", true)]
        [InlineData("-0.01", false)]
        [InlineData("100.001", false)]
        [InlineData("100000000000000000.00", false)]
        public void Price_must_fit_the_supported_money_range(
            string priceText,
            bool isValid)
        {
            var price = decimal.Parse(
                priceText,
                CultureInfo.InvariantCulture);

            var builder = CreateBuilder()
                .WithPrice(price);

            if (!isValid)
            {
                AssertInvalid(builder);
                return;
            }

            var draft = builder.Build();

            Assert.Equal(price, draft.PricePerKg);
        }

        [Fact]
        public void Missing_price_is_rejected_instead_of_becoming_zero()
        {
            var builder = CreateBuilder(includePrice: false);

            AssertInvalid(builder);
        }

        [Theory]
        [InlineData(0L)]
        [InlineData(-1L)]
        public void Publication_requires_positive_stock(long availableG)
        {
            var builder = CreateBuilder()
                .WithStock(availableG);

            AssertInvalid(builder);
        }

        [Theory]
        [InlineData(false, true, 1001L)]
        [InlineData(true, false, 1001L)]
        [InlineData(true, true, 1002L)]
        public void Inactive_or_mismatched_crop_and_grade_are_rejected(
            bool cropActive,
            bool gradeActive,
            long gradeCropId)
        {
            var crop = new Crop
            {
                Id = 1001,
                Name = "Tomatoes",
                IsActive = cropActive
            };

            var grade = new Grade
            {
                Id = 2001,
                CropId = gradeCropId,
                Code = "A",
                IsActive = gradeActive
            };

            var builder = CreateBuilder()
                .WithCropAndGrade(crop, grade);

            AssertInvalid(builder);
        }

        [Theory]
        [InlineData(DateTimeKind.Unspecified, DateTimeKind.Utc)]
        [InlineData(DateTimeKind.Utc, DateTimeKind.Unspecified)]
        [InlineData(DateTimeKind.Local, DateTimeKind.Local)]
        public void Pickup_timestamps_must_be_utc(
            DateTimeKind startKind,
            DateTimeKind endKind)
        {
            var start = DateTime.SpecifyKind(StartUtc, startKind);

            var end = DateTime.SpecifyKind(
                StartUtc.AddHours(2),
                endKind);

            var builder = CreateBuilder()
                .WithPickup("Farm gate", start, end);

            AssertInvalid(builder);
        }

        [Theory]
        [InlineData(0L)]
        [InlineData(1L)]
        [InlineData(2L)]
        public void Pickup_window_must_remain_increasing_at_stored_precision(
            long endOffsetTicks)
        {
            var start = StartUtc.AddTicks(1);
            var end = StartUtc.AddTicks(endOffsetTicks);

            // The cases cover:
            // 0: end before start.
            // 1: end equal to start.
            // 2: distinct instants within the same millisecond.
            var builder = CreateBuilder()
                .WithPickup("Farm gate", start, end);

            AssertInvalid(builder);
        }

        [Theory]
        [InlineData("  Use crates  ", "Use crates")]
        [InlineData(" \t\n ", null)]
        public void Draft_normalizes_pickup_times_and_text(
            string packingInput,
            string? expectedPacking)
        {
            var draft = CreateBuilder()
                .WithPickup(
                    "  Farm gate  ",
                    StartUtc.AddTicks(1234),
                    StartUtc.AddHours(2).AddTicks(9876))
                .WithPackingDetails(packingInput)
                .Build();

            Assert.Equal(StartUtc, draft.PickupStartUtc);
            Assert.Equal(StartUtc.AddHours(2), draft.PickupEndUtc);

            Assert.Equal(
                DateTimeKind.Utc,
                draft.PickupStartUtc.Kind);

            Assert.Equal(
                DateTimeKind.Utc,
                draft.PickupEndUtc.Kind);

            Assert.Equal("Farm gate", draft.PickupPoint);
            Assert.Equal(expectedPacking, draft.PackingDetails);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Oversized_pickup_or_packing_text_is_rejected(
            bool changePickupPoint)
        {
            var text = new string('x', 241);
            var builder = CreateBuilder();

            if (changePickupPoint)
            {
                builder.WithPickup(
                    text,
                    StartUtc,
                    StartUtc.AddHours(2));
            }
            else
            {
                builder.WithPackingDetails(text);
            }

            AssertInvalid(builder);
        }

        [Fact]
        public void Reusing_builder_preserves_old_draft_and_clears_old_percentage()
        {
            var crop = new Crop
            {
                Id = 1001,
                Name = "Tomatoes"
            };

            var grade = new Grade
            {
                Id = 2001,
                CropId = 1001,
                Code = "A"
            };

            var builder = CreateBuilder()
                .WithCropAndGrade(crop, grade)
                .WithPayment("ProduceAdvance", 25m);

            var original = builder.Build();

            // Change the source objects and reuse the builder.
            crop.Id = 1002;
            grade.Id = 2002;
            grade.CropId = 1002;

            var updated = builder
                .WithStock(200000)
                .WithPrice(50m)
                .WithPayment("CashOnDelivery")
                .Build();

            // The completed draft must keep its original values.
            Assert.Equal(1001L, original.CropId);
            Assert.Equal(2001L, original.GradeId);
            Assert.Equal(400000L, original.AvailableG);
            Assert.Equal(100m, original.PricePerKg);
            Assert.Equal("ProduceAdvance", original.PaymentTerm);
            Assert.Equal((decimal?)25m, original.AdvancePercent);

            // The new draft gets the new values.
            Assert.Equal(1002L, updated.CropId);
            Assert.Equal(2002L, updated.GradeId);
            Assert.Equal(200000L, updated.AvailableG);
            Assert.Equal(50m, updated.PricePerKg);
            Assert.Equal("CashOnDelivery", updated.PaymentTerm);
            Assert.Null(updated.AdvancePercent);
        }

        private static HarvestLotBuilder CreateBuilder(
            bool includePrice = true)
        {
            var crop = new Crop
            {
                Id = 1001,
                Name = "Tomatoes"
            };

            var grade = new Grade
            {
                Id = 2001,
                CropId = 1001,
                Code = "A"
            };

            var builder = new HarvestLotBuilder()
                .WithCropAndGrade(crop, grade)
                .WithStock(400000)
                .WithPayment("CashOnDelivery")
                .WithPickup(
                    "Farm gate",
                    StartUtc,
                    StartUtc.AddHours(2));

            if (includePrice)
            {
                builder.WithPrice(100m);
            }

            return builder;
        }

        private static void AssertInvalid(HarvestLotBuilder builder)
        {
            var error = Assert.Throws<CommandException>(
                () => builder.Build());

            Assert.Equal(400, error.Status);
            Assert.Equal("invalid_lot", error.Code);
        }
    }
}