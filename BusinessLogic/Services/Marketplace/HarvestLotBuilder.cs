using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Marketplace
{
    public class HarvestLotBuilder
    {
        private const decimal MaxPricePerKg = 99999999999999999.99m;

        private Crop? _crop;
        private Grade? _grade;

        private long _availableG;
        private decimal? _pricePerKg;

        private string? _paymentTerm;
        private decimal? _advancePercent;

        private string? _pickupPoint;
        private DateTime _pickupStartUtc;
        private DateTime _pickupEndUtc;

        private string? _packingDetails;

        public HarvestLotBuilder WithCropAndGrade(
            Crop? crop,
            Grade? grade)
        {
            _crop = crop;
            _grade = grade;

            return this;
        }

        public HarvestLotBuilder WithStock(long availableG)
        {
            _availableG = availableG;

            return this;
        }

        public HarvestLotBuilder WithPrice(decimal pricePerKg)
        {
            _pricePerKg = pricePerKg;

            return this;
        }

        public HarvestLotBuilder WithPayment(
            string? paymentTerm,
            decimal? advancePercent = null)
        {
            _paymentTerm = paymentTerm;
            _advancePercent = advancePercent;

            return this;
        }

        public HarvestLotBuilder WithPickup(
            string? pickupPoint,
            DateTime pickupStartUtc,
            DateTime pickupEndUtc)
        {
            _pickupPoint = pickupPoint;
            _pickupStartUtc = pickupStartUtc;
            _pickupEndUtc = pickupEndUtc;

            return this;
        }

        public HarvestLotBuilder WithPackingDetails(string? packingDetails)
        {
            _packingDetails = packingDetails;

            return this;
        }

        public HarvestLotDraft Build()
        {
            return Build(allowZeroStock: false);
        }

        public HarvestLotDraft BuildForEdit()
        {
            return Build(allowZeroStock: true);
        }

        private HarvestLotDraft Build(bool allowZeroStock)
        {
            var crop = _crop;
            var grade = _grade;

            if (crop == null || grade == null ||
                crop.Id <= 0 || grade.Id <= 0)
            {
                throw Invalid("Choose a valid crop and grade.");
            }

            if (!crop.IsActive || !grade.IsActive)
            {
                throw Invalid("Choose an active crop and grade.");
            }

            if (grade.CropId != crop.Id)
            {
                throw Invalid(
                    "The selected grade does not belong to the selected crop.");
            }

            if (_availableG < 0 || (!allowZeroStock && _availableG == 0))
            {
                throw Invalid(
                    allowZeroStock
                        ? "Available grams cannot be negative."
                        : "Available grams must be greater than zero when publishing a lot.");
            }

            if (!_pricePerKg.HasValue)
            {
                throw Invalid("Price per kilogram is required.");
            }

            var pricePerKg = _pricePerKg.Value;

            if (pricePerKg < 0m || pricePerKg > MaxPricePerKg)
            {
                throw Invalid(
                    "Price per kilogram is outside the supported range.");
            }

            if (decimal.Round(pricePerKg, 2) != pricePerKg)
            {
                throw Invalid(
                    "Price per kilogram can have at most two decimal places.");
            }

            var paymentTerm = _paymentTerm ?? "";
            var advancePercent = _advancePercent;

            if (paymentTerm == "ProduceAdvance")
            {
                if (!advancePercent.HasValue ||
                    advancePercent.Value <= 0m ||
                    advancePercent.Value > 100m ||
                    decimal.Round(advancePercent.Value, 2) != advancePercent.Value)
                {
                    throw Invalid(
                        "A produce advance requires a percentage above 0 and " +
                        "at most 100, with at most two decimal places.");
                }
            }
            else if (paymentTerm == "CashOnDelivery" ||
                     paymentTerm == "FreightOnlyAdvance")
            {
                if (advancePercent.HasValue)
                {
                    throw Invalid(
                        "An advance percentage is only allowed for a produce advance.");
                }
            }
            else
            {
                throw Invalid("Choose a supported payment term.");
            }

            var pickupPoint = (_pickupPoint ?? "").Trim();

            if (string.IsNullOrWhiteSpace(pickupPoint))
            {
                throw Invalid("Pickup point is required.");
            }

            if (pickupPoint.Length > 240)
            {
                throw Invalid(
                    "Pickup point must not exceed 240 characters.");
            }

            if (_pickupStartUtc.Kind != DateTimeKind.Utc ||
                _pickupEndUtc.Kind != DateTimeKind.Utc)
            {
                throw Invalid(
                    "Pickup start and end must be UTC timestamps.");
            }

            // Match the precision used by the database.
            var pickupStartUtc = ToMilliseconds(_pickupStartUtc);
            var pickupEndUtc = ToMilliseconds(_pickupEndUtc);

            if (pickupStartUtc >= pickupEndUtc)
            {
                throw Invalid(
                    "Pickup end must be after pickup start.");
            }

            var packingDetails = _packingDetails?.Trim();

            if (string.IsNullOrWhiteSpace(packingDetails))
            {
                packingDetails = null;
            }

            if (packingDetails != null && packingDetails.Length > 240)
            {
                throw Invalid(
                    "Packing details must not exceed 240 characters.");
            }

            return new HarvestLotDraft(
                crop.Id,
                grade.Id,
                _availableG,
                pricePerKg,
                paymentTerm,
                advancePercent,
                pickupPoint,
                pickupStartUtc,
                pickupEndUtc,
                packingDetails);
        }

        private static DateTime ToMilliseconds(DateTime value)
        {
            var ticks = value.Ticks -
                (value.Ticks % TimeSpan.TicksPerMillisecond);

            return new DateTime(ticks, DateTimeKind.Utc);
        }

        private static CommandException Invalid(string message)
        {
            return new CommandException(
                400,
                "invalid_lot",
                message);
        }
    }

    public sealed class HarvestLotDraft
    {
        public long CropId { get; }

        public long GradeId { get; }

        public long AvailableG { get; }

        public decimal PricePerKg { get; }

        public string PaymentTerm { get; }

        public decimal? AdvancePercent { get; }

        public string PickupPoint { get; }

        public DateTime PickupStartUtc { get; }

        public DateTime PickupEndUtc { get; }

        public string? PackingDetails { get; }

        internal HarvestLotDraft(
            long cropId,
            long gradeId,
            long availableG,
            decimal pricePerKg,
            string paymentTerm,
            decimal? advancePercent,
            string pickupPoint,
            DateTime pickupStartUtc,
            DateTime pickupEndUtc,
            string? packingDetails)
        {
            CropId = cropId;
            GradeId = gradeId;
            AvailableG = availableG;
            PricePerKg = pricePerKg;
            PaymentTerm = paymentTerm;
            AdvancePercent = advancePercent;
            PickupPoint = pickupPoint;
            PickupStartUtc = pickupStartUtc;
            PickupEndUtc = pickupEndUtc;
            PackingDetails = packingDetails;
        }
    }
}