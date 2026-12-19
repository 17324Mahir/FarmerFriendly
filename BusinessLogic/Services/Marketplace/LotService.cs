using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.BLL.Services.Identity;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Marketplace
{
    public class LotService : ILotService
    {
        private const int PageSize = 50;

        private readonly ILotRepository _reads;
        private readonly ICommandRunner _commands;

        public LotService(ILotRepository reads, ICommandRunner commands)
        {
            _reads = reads;
            _commands = commands;
        }

        public Task<CommandResponse> PublishAsync(
            PublishLotDto input,
            CurrentActor actor,
            IReadOnlyList<string?> submission,
            CancellationToken cancellationToken = default)
        {
            MarketplaceHttp.RequireRole(actor, ParticipantRoles.Farmer);
            var inputDraft = Normalize(input);
            var key = MarketplaceHttp.ParseSubmissionKey(submission);

            return _commands.RunAsync(
                actor, "lot.publish", null, key, inputDraft,
                (scope, token) =>
                {
                    MarketplaceHttp.RequireRole(
                        actor,
                        ParticipantRoles.Farmer);

                    return Task.CompletedTask;
                },
                async (scope, token) =>
                {
                    var repository =
                        scope.Services.GetRequiredService<ILotRepository>();

                    var draft = await BuildDraftAsync(
                        repository,
                        inputDraft,
                        false,
                        token);

                    // A fresh entity belongs to this retry's context
                    // and transaction.
                    var lot = new Lot
                    {
                        CooperativeId = actor.CooperativeId,
                        FarmerId = actor.UserId,
                        PublicationState = "Published",
                        OfferRevision = 1,
                        PublishedAtUtc = MarketplaceHttp.NormalizeUtc(
                            DateTime.UtcNow,
                            "publishedAtUtc")
                    };

                    Apply(lot, draft);
                    repository.AddLot(lot);

                    await repository.SaveChangesAsync(token);

                    var stored = await repository.FindLotAsync(
                        actor.CooperativeId,
                        lot.Id,
                        token) ?? throw Missing();

                    return new CommandResponse(
                        201,
                        OwnerView(stored),
                        stored.Version);
                },
                cancellationToken);
        }

        public async Task<PageDto<LotSummaryDto>> ListPublishedAsync(
            LotQueryDto query,
            CancellationToken cancellationToken = default)
        {
            if (query.CropId.HasValue)
            {
                MarketplaceHttp.Positive(
                    query.CropId.Value,
                    "cropId");
            }

            if (query.GradeId.HasValue)
            {
                MarketplaceHttp.Positive(
                    query.GradeId.Value,
                    "gradeId");
            }

            var from = MarketplaceHttp.ParseUtcFilter(
                query.PickupFromUtc,
                "pickupFromUtc");

            var until = MarketplaceHttp.ParseUtcFilter(
                query.PickupUntilUtc,
                "pickupUntilUtc");

            if (from.HasValue &&
                until.HasValue &&
                from.Value >= until.Value)
            {
                throw MarketplaceHttp.Invalid(
                    "Pickup until must be after pickup from.");
            }

            var after = MarketplaceHttp.ParseLotCursor(query.Cursor);

            var rows = await _reads.ListPublishedLotsAsync(
                Cooperative.PilotId,
                query.CropId,
                query.GradeId,
                from,
                until,
                after.PickupStartUtc,
                after.LotId,
                PageSize + 1,
                cancellationToken);

            return new PageDto<LotSummaryDto>
            {
                Items = rows
                    .Take(PageSize)
                    .Select(SummaryView)
                    .ToList(),

                NextCursor = rows.Count > PageSize
                    ? MarketplaceHttp.MakeLotCursor(
                        rows[PageSize - 1].PickupStartUtc,
                        rows[PageSize - 1].Id)
                    : null
            };
        }

        public async Task<PageDto<FarmerLotDto>> ListFarmerAsync(
            int farmerId,
            CurrentActor actor,
            string? cursor,
            CancellationToken cancellationToken = default)
        {
            MarketplaceHttp.Positive(farmerId, "farmerId");

            if (!ParticipantResource
                .Farmer(actor.CooperativeId, farmerId)
                .Allows(actor))
            {
                throw Forbidden();
            }

            var after = MarketplaceHttp.ParseIdCursor(cursor);

            var rows = await _reads.ListFarmerLotsAsync(
                actor.CooperativeId,
                farmerId,
                after,
                PageSize + 1,
                cancellationToken);

            return new PageDto<FarmerLotDto>
            {
                Items = rows
                    .Take(PageSize)
                    .Select(OwnerView)
                    .ToList(),

                NextCursor = rows.Count > PageSize
                    ? MarketplaceHttp.MakeIdCursor(
                        rows[PageSize - 1].Id)
                    : null
            };
        }

        public async Task<CommandResponse> ReadAsync(
            long lotId,
            CurrentActor? actor,
            CancellationToken cancellationToken = default)
        {
            MarketplaceHttp.Positive(lotId, "lotId");

            var cooperativeId =
                actor?.CooperativeId ?? Cooperative.PilotId;

            var lot = await _reads.FindLotAsync(
                cooperativeId,
                lotId,
                cancellationToken) ?? throw Missing();

            if (ParticipantResource
                .Farmer(lot.CooperativeId, lot.FarmerId)
                .Allows(actor))
            {
                return new CommandResponse(
                    200,
                    OwnerView(lot),
                    lot.Version);
            }

            if (lot.PublicationState != "Published" ||
                lot.AvailableG <= 0)
            {
                throw Missing();
            }

            // Construct the base DTO itself,
            // never an owner DTO cast to its base.
            return new CommandResponse(
                200,
                SummaryView(lot));
        }

        public async Task<CommandResponse> ReadFarmerAsync(
            int farmerId,
            long lotId,
            CurrentActor actor,
            CancellationToken cancellationToken = default)
        {
            var lot = await OwnerLotAsync(
                _reads,
                lotId,
                farmerId,
                actor,
                cancellationToken);

            return new CommandResponse(
                200,
                OwnerView(lot),
                lot.Version);
        }

        public Task<CommandResponse> EditAsync(
            long lotId,
            int? farmerId,
            EditLotDto input,
            CurrentActor actor,
            IReadOnlyList<string?> submission,
            IReadOnlyList<string?> version,
            CancellationToken cancellationToken = default)
        {
            MarketplaceHttp.RequireRole(
                actor,
                ParticipantRoles.Farmer);

            var inputDraft = Normalize(input);

            var key = MarketplaceHttp.ParseSubmissionKey(
                submission,
                required: false);

            return _commands.RunAsync(
                actor, "lot.edit", lotId, key, inputDraft,
                async (scope, token) =>
                {
                    var repository =
                        scope.Services.GetRequiredService<ILotRepository>();

                    await OwnerLotAsync(
                        repository,
                        lotId,
                        farmerId,
                        actor,
                        token);
                },
                async (scope, token) =>
                {
                    var repository =
                        scope.Services.GetRequiredService<ILotRepository>();

                    var lot = await OwnerLotAsync(
                        repository,
                        lotId,
                        farmerId,
                        actor,
                        token);

                    MarketplaceHttp.RequireVersion(
                        version,
                        lot.Version);

                    RequirePublished(lot);

                    var draft = await BuildDraftAsync(
                        repository,
                        inputDraft,
                        true,
                        token);

                    // Releases and physical returns credit the original lot by ID.
                    // Check under the same lot lock used by stock allocation.
                    var reclassifying = lot.CropId != draft.CropId || lot.GradeId != draft.GradeId;
                    var restorable = reclassifying || draft.AvailableG > lot.AvailableG
                        ? await repository.RestorableGramsAsync(lot.Id, token)
                        : 0L;

                    if (reclassifying && restorable > 0)
                    {
                        throw new CommandException(
                            409,
                            "allocation_conflict",
                            "Stock is reserved or collected. Publish a new lot for a different crop or grade.");
                    }

                    if (draft.AvailableG > long.MaxValue - restorable)
                    {
                        throw new CommandException(
                            409,
                            "allocation_conflict",
                            "Leave enough capacity for reserved or collected stock to return.");
                    }

                    if (CommercialTermsChanged(lot, draft))
                    {
                        if (lot.OfferRevision == int.MaxValue)
                        {
                            throw new CommandException(
                                409,
                                "revision_limit",
                                "This offer cannot be revised further.");
                        }

                        lot.OfferRevision++;
                    }

                    Apply(lot, draft);

                    await repository.SaveChangesAsync(token);

                    var stored = await repository.FindLotAsync(
                        actor.CooperativeId,
                        lot.Id,
                        token) ?? throw Missing();

                    return new CommandResponse(
                        200,
                        OwnerView(stored),
                        stored.Version);
                },
                cancellationToken);
        }

        public Task<CommandResponse> WithdrawAsync(
            long lotId,
            int? farmerId,
            CurrentActor actor,
            IReadOnlyList<string?> submission,
            IReadOnlyList<string?> version,
            CancellationToken cancellationToken = default)
        {
            MarketplaceHttp.RequireRole(
                actor,
                ParticipantRoles.Farmer);

            var key = MarketplaceHttp.ParseSubmissionKey(submission);

            return _commands.RunAsync(
                actor, "lot.withdraw", lotId, key, new { },
                async (scope, token) =>
                {
                    var repository =
                        scope.Services.GetRequiredService<ILotRepository>();

                    await OwnerLotAsync(
                        repository,
                        lotId,
                        farmerId,
                        actor,
                        token);
                },
                async (scope, token) =>
                {
                    var repository =
                        scope.Services.GetRequiredService<ILotRepository>();

                    var lot = await OwnerLotAsync(
                        repository,
                        lotId,
                        farmerId,
                        actor,
                        token);

                    MarketplaceHttp.RequireVersion(
                        version,
                        lot.Version);

                    RequirePublished(lot);

                    lot.PublicationState = "Withdrawn";

                    await repository.SaveChangesAsync(token);

                    // Preserve the unallocated balance
                    // and all request references.
                    return new CommandResponse(
                        200,
                        OwnerView(lot),
                        lot.Version);
                },
                cancellationToken);
        }

        private static HarvestLotDraft Normalize(PublishLotDto input)
        {
            MarketplaceHttp.Positive(input.CropId, "cropId");
            MarketplaceHttp.Positive(input.GradeId, "gradeId");

            return new HarvestLotDraft(
                input.CropId,
                input.GradeId,
                input.AvailableG,
                input.PricePerKg,
                MarketplaceHttp.RequiredText(
                    input.PaymentTerm,
                    24,
                    "paymentTerm"),
                input.AdvancePercent,
                MarketplaceHttp.RequiredText(
                    input.PickupPoint,
                    240,
                    "pickupPoint"),
                MarketplaceHttp.NormalizeUtc(
                    input.PickupStartUtc,
                    "pickupStartUtc"),
                MarketplaceHttp.NormalizeUtc(
                    input.PickupEndUtc,
                    "pickupEndUtc"),
                MarketplaceHttp.OptionalText(
                    input.PackingDetails,
                    240,
                    "packingDetails"));
        }

        private static async Task<HarvestLotDraft> BuildDraftAsync(
            ILotRepository repository,
            HarvestLotDraft input,
            bool editing,
            CancellationToken cancellationToken)
        {
            var crop = await repository.FindCropAsync(
                input.CropId,
                cancellationToken);

            var grade = await repository.FindGradeAsync(
                input.GradeId,
                cancellationToken);

            var builder = new HarvestLotBuilder()
                .WithCropAndGrade(crop, grade)
                .WithStock(input.AvailableG)
                .WithPrice(input.PricePerKg)
                .WithPayment(
                    input.PaymentTerm,
                    input.AdvancePercent)
                .WithPickup(
                    input.PickupPoint,
                    input.PickupStartUtc,
                    input.PickupEndUtc)
                .WithPackingDetails(input.PackingDetails);

            return editing
                ? builder.BuildForEdit()
                : builder.Build();
        }

        private static async Task<Lot> OwnerLotAsync(
            ILotRepository repository,
            long lotId,
            int? farmerId,
            CurrentActor actor,
            CancellationToken cancellationToken)
        {
            MarketplaceHttp.Positive(lotId, "lotId");

            if (farmerId.HasValue)
            {
                MarketplaceHttp.Positive(
                    farmerId.Value,
                    "farmerId");
            }

            var lot = await repository.FindLotAsync(
                actor.CooperativeId,
                lotId,
                cancellationToken) ?? throw Missing();

            // Check the linked parent before applying
            // the same owner policy.
            if (farmerId.HasValue &&
                lot.FarmerId != farmerId.Value)
            {
                throw Missing();
            }

            if (!ParticipantResource
                .Farmer(lot.CooperativeId, lot.FarmerId)
                .Allows(actor))
            {
                throw Forbidden();
            }

            return lot;
        }

        private static bool CommercialTermsChanged(
            Lot lot,
            HarvestLotDraft draft)
        {
            return lot.CropId != draft.CropId ||
                lot.GradeId != draft.GradeId ||
                lot.PricePerKg != draft.PricePerKg ||
                lot.PaymentTerm != draft.PaymentTerm ||
                lot.AdvancePercent != draft.AdvancePercent ||
                lot.PickupPoint != draft.PickupPoint ||
                lot.PickupStartUtc != draft.PickupStartUtc ||
                lot.PickupEndUtc != draft.PickupEndUtc ||
                lot.PackingDetails != draft.PackingDetails;
        }

        private static void Apply(
            Lot lot,
            HarvestLotDraft draft)
        {
            lot.CropId = draft.CropId;
            lot.GradeId = draft.GradeId;
            lot.AvailableG = draft.AvailableG;
            lot.PricePerKg = draft.PricePerKg;
            lot.PaymentTerm = draft.PaymentTerm;
            lot.AdvancePercent = draft.AdvancePercent;
            lot.PickupPoint = draft.PickupPoint;
            lot.PickupStartUtc = draft.PickupStartUtc;
            lot.PickupEndUtc = draft.PickupEndUtc;
            lot.PackingDetails = draft.PackingDetails;
        }

        private static LotSummaryDto SummaryView(Lot lot)
        {
            var result = new LotSummaryDto();

            CopySummary(lot, result);

            return result;
        }

        private static FarmerLotDto OwnerView(Lot lot)
        {
            var result = new FarmerLotDto
            {
                PickupPoint = lot.PickupPoint,
                PackingDetails = lot.PackingDetails,
                OfferRevision = lot.OfferRevision,
                PublishedAtUtc = lot.PublishedAtUtc,
                Etag = MarketplaceHttp.Tag(lot.Version)
            };

            CopySummary(lot, result);

            return result;
        }

        private static void CopySummary(
            Lot lot,
            LotSummaryDto result)
        {
            var grade = lot.Grade
                ?? throw new InvalidOperationException(
                    "Load the lot grade before mapping.");

            var crop = grade.Crop
                ?? throw new InvalidOperationException(
                    "Load the crop before mapping.");

            var farmer = lot.Farmer
                ?? throw new InvalidOperationException(
                    "Load the farmer before mapping.");

            result.LotId = lot.Id;
            result.CropId = lot.CropId;
            result.GradeId = lot.GradeId;
            result.CropName = crop.Name;
            result.GradeCode = grade.Code;
            result.FarmLabel = farmer.DisplayName;
            result.AvailableG = lot.AvailableG;
            result.PricePerKg = lot.PricePerKg;
            result.PaymentTerm = lot.PaymentTerm;
            result.AdvancePercent = lot.AdvancePercent;
            result.PickupStartUtc = lot.PickupStartUtc;
            result.PickupEndUtc = lot.PickupEndUtc;
            result.PublicationState = lot.PublicationState;
        }

        private static void RequirePublished(Lot lot)
        {
            if (lot.PublicationState != "Published")
            {
                throw new CommandException(
                    409,
                    "lot_withdrawn",
                    "A withdrawn lot cannot be changed.");
            }
        }

        private static CommandException Missing()
        {
            return new CommandException(
                404,
                "not_found",
                "Lot not found.");
        }

        private static CommandException Forbidden()
        {
            return new CommandException(
                403,
                "forbidden",
                "Access denied.");
        }
    }
}
