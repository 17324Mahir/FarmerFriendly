using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Mappers;

public static class MarketplaceMapper
{
    public static CropOptionDto ToCropOption(ActiveCropReadModel crop) =>
        new(crop.CropId, crop.Name,
            crop.Grades.Select(grade => new GradeOptionDto(grade.GradeId, grade.Code)).ToArray());

    public static LotSummaryDto ToLotSummary(Lot lot)
    {
        var grade = lot.Grade
            ?? throw new InvalidOperationException("Load the lot grade before mapping.");
        var crop = grade.Crop
            ?? throw new InvalidOperationException("Load the crop before mapping.");
        var farmer = lot.Farmer
            ?? throw new InvalidOperationException("Load the farmer before mapping.");

        return new LotSummaryDto
        {
            LotId = lot.Id,
            CropId = lot.CropId,
            GradeId = lot.GradeId,
            CropName = crop.Name,
            GradeCode = grade.Code,
            FarmLabel = farmer.DisplayName,
            AvailableG = lot.AvailableG,
            PricePerKg = lot.PricePerKg,
            PaymentTerm = lot.PaymentTerm,
            AdvancePercent = lot.AdvancePercent,
            PickupStartUtc = lot.PickupStartUtc,
            PickupEndUtc = lot.PickupEndUtc,
            PublicationState = lot.PublicationState
        };
    }

    public static FarmerLotDto ToFarmerLot(Lot lot, string etag)
    {
        var summary = ToLotSummary(lot);
        return new FarmerLotDto
        {
            LotId = summary.LotId,
            CropId = summary.CropId,
            GradeId = summary.GradeId,
            CropName = summary.CropName,
            GradeCode = summary.GradeCode,
            FarmLabel = summary.FarmLabel,
            AvailableG = summary.AvailableG,
            PricePerKg = summary.PricePerKg,
            PaymentTerm = summary.PaymentTerm,
            AdvancePercent = summary.AdvancePercent,
            PickupStartUtc = summary.PickupStartUtc,
            PickupEndUtc = summary.PickupEndUtc,
            PublicationState = summary.PublicationState,
            PickupPoint = lot.PickupPoint,
            PackingDetails = lot.PackingDetails,
            OfferRevision = lot.OfferRevision,
            PublishedAtUtc = lot.PublishedAtUtc,
            Etag = etag
        };
    }

    public static RequestSummaryDto ToRequestSummary(BuyerRequest request, string etag) =>
        new()
        {
            RequestId = request.Id,
            CropId = request.CropId,
            GradeId = request.GradeId,
            CropName = request.Grade?.Crop?.Name ?? "",
            GradeCode = request.Grade?.Code ?? "",
            RequestedG = request.RequestedG,
            DeliveryStartUtc = request.DeliveryStartUtc,
            DeliveryEndUtc = request.DeliveryEndUtc,
            Status = request.Status,
            Revision = request.Revision,
            AssignedCoordinatorId = request.AssignedCoordinatorId,
            SubmittedAtUtc = request.SubmittedAtUtc,
            Etag = etag
        };

    public static RequestDetailsDto ToRequestDetails(
        BuyerRequest request,
        IEnumerable<RequestLotRef> references,
        string etag)
    {
        var sources = references.OrderBy(reference => reference.LotId).ToList();
        var summary = ToRequestSummary(request, etag);

        return new RequestDetailsDto
        {
            RequestId = summary.RequestId,
            CropId = summary.CropId,
            GradeId = summary.GradeId,
            CropName = summary.CropName,
            GradeCode = summary.GradeCode,
            RequestedG = summary.RequestedG,
            DeliveryStartUtc = summary.DeliveryStartUtc,
            DeliveryEndUtc = summary.DeliveryEndUtc,
            Status = summary.Status,
            Revision = summary.Revision,
            AssignedCoordinatorId = summary.AssignedCoordinatorId,
            SubmittedAtUtc = summary.SubmittedAtUtc,
            Etag = summary.Etag,
            Destination = request.Destination,
            StorageFrom = request.StorageFrom,
            StorageUntil = request.StorageUntil,
            LotIds = sources.Select(reference => reference.LotId).ToArray(),
            Lots = sources
                .Where(reference => reference.Lot is not null)
                .Select(reference => ToLotSummary(reference.Lot!))
                .ToList()
        };
    }
}
