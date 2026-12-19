using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.BLL.Services.Identity;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Marketplace
{
    public class BuyerRequestService : IBuyerRequestService
    {
        private const int PageSize = 50;

        private readonly IBuyerRequestRepository _requests;
        private readonly ICommandRunner _commands;

        public BuyerRequestService(
            IBuyerRequestRepository requests,
            ICommandRunner commands)
        {
            _requests = requests;
            _commands = commands;
        }

        public async Task<object> ListAsync(
            CurrentActor actor,
            string? cursor,
            int? linkedBuyerId,
            CancellationToken cancellationToken)
        {
            var afterId = MarketplaceHttp.ParseIdCursor(cursor);

            if (actor.Role == ParticipantRoles.Buyer)
            {
                MarketplaceHttp.RequireRole(
                    actor,
                    ParticipantRoles.Buyer);

                if (linkedBuyerId.HasValue &&
                    linkedBuyerId.Value != actor.UserId)
                {
                    throw Forbidden();
                }

                var rows = await _requests.ListBuyerAsync(
                    actor.CooperativeId,
                    actor.UserId,
                    afterId,
                    PageSize + 1,
                    cancellationToken);

                var nextCursor = NextCursor(rows);
                var page = rows.Take(PageSize).ToList();

                var references = await _requests.ReadReferencesAsync(
                    page.Select(request => request.Id).ToArray(),
                    cancellationToken);

                var byRequest = references.ToLookup(
                    reference => reference.RequestId);

                return new PageDto<RequestDetailsDto>
                {
                    Items = page.Select(request =>
                        Details(request, byRequest[request.Id])).ToList(),

                    NextCursor = nextCursor
                };
            }

            MarketplaceHttp.RequireRole(
                actor,
                ParticipantRoles.Coordinator);

            if (linkedBuyerId.HasValue)
            {
                throw Forbidden();
            }

            var queue = await _requests.ListCoordinatorAsync(
                actor.CooperativeId,
                actor.UserId,
                afterId,
                PageSize + 1,
                cancellationToken);

            return new PageDto<RequestSummaryDto>
            {
                Items = queue
                    .Take(PageSize)
                    .Select(Summary)
                    .ToList(),

                NextCursor = NextCursor(queue)
            };
        }

        public async Task<CommandResponse> ReadAsync(
            long requestId,
            int? linkedBuyerId,
            CurrentActor actor,
            CancellationToken cancellationToken)
        {
            var request = await _requests.ReadAsync(
                requestId,
                cancellationToken);

            RequireRelationship(request, linkedBuyerId);

            if (!ParticipantResource
                    .Buyer(request!.CooperativeId, request.BuyerId)
                    .Allows(actor) &&
                !ParticipantResource
                    .Coordinator(
                        request.CooperativeId,
                        request.AssignedCoordinatorId)
                    .Allows(actor))
            {
                throw Forbidden();
            }

            var references = await _requests.ReadReferencesAsync(
                new[] { request.Id },
                cancellationToken);

            return new CommandResponse(
                200,
                Details(request, references),
                request.Version);
        }

        public Task<CommandResponse> CreateAsync(
            CreateRequestDto input,
            CurrentActor actor,
            IReadOnlyList<string?> submissionHeaders,
            CancellationToken cancellationToken)
        {
            MarketplaceHttp.RequireRole(
                actor,
                ParticipantRoles.Buyer);

            var body = Normalize(input);

            var key = MarketplaceHttp.ParseSubmissionKey(
                submissionHeaders);

            return _commands.RunAsync(
                actor, "request.create", null, key, body,
                (scope, token) =>
                {
                    MarketplaceHttp.RequireRole(
                        actor,
                        ParticipantRoles.Buyer);

                    return Task.CompletedTask;
                },
                async (scope, token) =>
                {
                    var repository = Repository(scope);

                    await ValidateSelectionAsync(
                        repository,
                        body,
                        actor,
                        null,
                        token);

                    // A retry receives a fresh entity,
                    // and the session supplies ownership.
                    var request = new BuyerRequest
                    {
                        CooperativeId = actor.CooperativeId,
                        BuyerId = actor.UserId,
                        Status = "Open",
                        Revision = 1,
                        SubmittedAtUtc = MarketplaceHttp.NormalizeUtc(
                            DateTime.UtcNow,
                            "submission time")
                    };

                    ApplyInput(request, body);
                    repository.Add(request);

                    await repository.SaveChangesAsync(token);

                    await repository.ReplaceReferencesAsync(
                        request.Id,
                        body.LotIds,
                        token);

                    await repository.SaveChangesAsync(token);

                    return await ResponseAsync(
                        repository,
                        request.Id,
                        201,
                        token);
                },
                cancellationToken);
        }

        public Task<CommandResponse> AmendAsync(
            long requestId,
            int? linkedBuyerId,
            UpdateRequestDto input,
            CurrentActor actor,
            IReadOnlyList<string?> submissionHeaders,
            IReadOnlyList<string?> versionHeaders,
            CancellationToken cancellationToken)
        {
            MarketplaceHttp.RequireRole(
                actor,
                ParticipantRoles.Buyer);

            var body = Normalize(input);

            var key = MarketplaceHttp.ParseSubmissionKey(
                submissionHeaders,
                required: false);

            return _commands.RunAsync(
                actor, "request.amend", requestId, key, body,
                (scope, token) => AuthorizeOwnerAsync(
                    scope,
                    requestId,
                    linkedBuyerId,
                    actor,
                    token),
                async (scope, token) =>
                {
                    var repository = Repository(scope);

                    var request = await repository.LockAsync(
                        requestId,
                        token) ?? throw Missing();

                    MarketplaceHttp.RequireVersion(
                        versionHeaders,
                        request.Version);

                    RequireOpen(request);

                    await ValidateSelectionAsync(
                        repository,
                        body,
                        actor,
                        request,
                        token);

                    ApplyInput(request, body);
                    IncrementRevision(request);

                    await repository.ReplaceReferencesAsync(
                        request.Id,
                        body.LotIds,
                        token);

                    await repository.SaveChangesAsync(token);

                    return await ResponseAsync(
                        repository,
                        request.Id,
                        200,
                        token);
                },
                cancellationToken);
        }

        public Task<CommandResponse> CancelAsync(
            long requestId,
            int? linkedBuyerId,
            CurrentActor actor,
            IReadOnlyList<string?> submissionHeaders,
            IReadOnlyList<string?> versionHeaders,
            CancellationToken cancellationToken)
        {
            MarketplaceHttp.RequireRole(
                actor,
                ParticipantRoles.Buyer);

            var key = MarketplaceHttp.ParseSubmissionKey(
                submissionHeaders);

            return _commands.RunAsync(
                actor, "request.cancel", requestId, key, new { },
                (scope, token) => AuthorizeOwnerAsync(
                    scope,
                    requestId,
                    linkedBuyerId,
                    actor,
                    token),
                async (scope, token) =>
                {
                    var repository = Repository(scope);

                    var request = await repository.LockAsync(
                        requestId,
                        token) ?? throw Missing();

                    MarketplaceHttp.RequireVersion(
                        versionHeaders,
                        request.Version);

                    RequireOpen(request);

                    request.Status = "Cancelled";
                    IncrementRevision(request);

                    await repository.SaveChangesAsync(token);

                    return await ResponseAsync(
                        repository,
                        request.Id,
                        200,
                        token);
                },
                cancellationToken);
        }

        private static IBuyerRequestRepository Repository(
            CommandScope scope)
        {
            return scope.Services
                .GetRequiredService<IBuyerRequestRepository>();
        }

        private static async Task AuthorizeOwnerAsync(
            CommandScope scope,
            long requestId,
            int? linkedBuyerId,
            CurrentActor actor,
            CancellationToken cancellationToken)
        {
            var request = await Repository(scope).LockAsync(
                requestId,
                cancellationToken);

            RequireRelationship(request, linkedBuyerId);

            if (!ParticipantResource
                    .Buyer(request!.CooperativeId, request.BuyerId)
                    .Allows(actor))
            {
                throw Forbidden();
            }
        }

        private static void RequireRelationship(
            BuyerRequest? request,
            int? linkedBuyerId)
        {
            if (request is null ||
                (linkedBuyerId.HasValue &&
                 request.BuyerId != linkedBuyerId.Value))
            {
                throw Missing();
            }
        }

        private static CreateRequestDto Normalize(
            CreateRequestDto input)
        {
            MarketplaceHttp.Positive(input.CropId, "crop ID");
            MarketplaceHttp.Positive(input.GradeId, "grade ID");
            MarketplaceHttp.Positive(input.RequestedG, "requested grams");

            var start = MarketplaceHttp.NormalizeUtc(
                input.DeliveryStartUtc,
                "delivery start");

            var end = MarketplaceHttp.NormalizeUtc(
                input.DeliveryEndUtc,
                "delivery end");

            if (start >= end)
            {
                throw MarketplaceHttp.Invalid(
                    "Delivery start must be before delivery end.");
            }

            if (input.StorageFrom.HasValue != input.StorageUntil.HasValue ||
                (input.StorageFrom.HasValue &&
                 input.StorageFrom.Value >= input.StorageUntil!.Value))
            {
                throw MarketplaceHttp.Invalid(
                    "Supply both storage dates with storageFrom before storageUntil, or omit both.");
            }

            if (input.LotIds is null ||
                input.LotIds.Any(id => id <= 0) ||
                input.LotIds.Distinct().Count() != input.LotIds.Length)
            {
                throw MarketplaceHttp.Invalid(
                    "lotIds must be an array of distinct positive IDs.");
            }

            return new CreateRequestDto
            {
                CropId = input.CropId,
                GradeId = input.GradeId,
                RequestedG = input.RequestedG,

                Destination = MarketplaceHttp.RequiredText(
                    input.Destination,
                    240,
                    "destination"),

                DeliveryStartUtc = start,
                DeliveryEndUtc = end,
                StorageFrom = input.StorageFrom,
                StorageUntil = input.StorageUntil,
                LotIds = input.LotIds.OrderBy(id => id).ToArray()
            };
        }

        private static async Task ValidateSelectionAsync(
            IBuyerRequestRepository repository,
            CreateRequestDto input,
            CurrentActor actor,
            BuyerRequest? existing,
            CancellationToken cancellationToken)
        {
            var crop = await repository.ReadCropAsync(
                input.CropId,
                cancellationToken);

            var grade = await repository.ReadGradeAsync(
                input.GradeId,
                cancellationToken);

            var unchangedCategory = existing is not null &&
                existing.CropId == input.CropId &&
                existing.GradeId == input.GradeId;

            if (crop is null ||
                grade is null ||
                grade.CropId != crop.Id ||
                (!unchangedCategory &&
                 (!crop.IsActive || !grade.IsActive)))
            {
                throw MarketplaceHttp.Invalid(
                    "Select an active crop and its matching active grade.");
            }

            var retainedIds = new HashSet<long>();

            if (existing is not null)
            {
                var references = await repository.ReadReferencesAsync(
                    new[] { existing.Id },
                    cancellationToken);

                retainedIds.UnionWith(
                    references.Select(reference => reference.LotId));
            }

            var lots = await repository.ReadLotsAsync(
                input.LotIds,
                cancellationToken);

            if (lots.Count != input.LotIds.Length ||
                lots.Any(lot =>
                    lot.CooperativeId != actor.CooperativeId ||
                    lot.CropId != input.CropId ||
                    lot.GradeId != input.GradeId ||
                    (!retainedIds.Contains(lot.Id) &&
                     (lot.PublicationState != "Published" ||
                      lot.AvailableG <= 0))))
            {
                throw MarketplaceHttp.Invalid(
                    "Each new preferred source must be a visible lot with the same cooperative, crop and grade.");
            }

            // Preferred sources express interest only.
            // They never reserve or reduce stock.
        }

        private static void ApplyInput(
            BuyerRequest request,
            CreateRequestDto input)
        {
            request.CropId = input.CropId;
            request.GradeId = input.GradeId;
            request.RequestedG = input.RequestedG;
            request.Destination = input.Destination;
            request.DeliveryStartUtc = input.DeliveryStartUtc;
            request.DeliveryEndUtc = input.DeliveryEndUtc;
            request.StorageFrom = input.StorageFrom;
            request.StorageUntil = input.StorageUntil;
        }

        private static void RequireOpen(BuyerRequest request)
        {
            if (request.Status != "Open")
            {
                throw new CommandException(
                    409,
                    "request_not_open",
                    "Only an Open request can be amended or cancelled.");
            }
        }

        private static void IncrementRevision(BuyerRequest request)
        {
            if (request.Revision == int.MaxValue)
            {
                throw new CommandException(
                    409,
                    "revision_limit",
                    "This request cannot be revised further.");
            }

            request.Revision++;
        }

        private static async Task<CommandResponse> ResponseAsync(
            IBuyerRequestRepository repository,
            long id,
            int status,
            CancellationToken cancellationToken)
        {
            var request = await repository.ReadAsync(
                id,
                cancellationToken) ?? throw Missing();

            var references = await repository.ReadReferencesAsync(
                new[] { id },
                cancellationToken);

            return new CommandResponse(
                status,
                Details(request, references),
                request.Version);
        }

        private static string? NextCursor(List<BuyerRequest> rows)
        {
            return rows.Count > PageSize
                ? MarketplaceHttp.MakeIdCursor(rows[PageSize - 1].Id)
                : null;
        }

        private static RequestSummaryDto Summary(
            BuyerRequest request)
        {
            var result = new RequestSummaryDto();

            FillSummary(result, request);

            return result;
        }

        private static RequestDetailsDto Details(
            BuyerRequest request,
            IEnumerable<RequestLotRef> references)
        {
            var sources = references
                .OrderBy(reference => reference.LotId)
                .ToList();

            var result = new RequestDetailsDto
            {
                Destination = request.Destination,
                StorageFrom = request.StorageFrom,
                StorageUntil = request.StorageUntil,

                LotIds = sources
                    .Select(reference => reference.LotId)
                    .ToArray(),

                Lots = sources
                    .Where(reference => reference.Lot is not null)
                    .Select(reference => PublicLot(reference.Lot!))
                    .ToList()
            };

            FillSummary(result, request);

            return result;
        }

        private static void FillSummary(
            RequestSummaryDto result,
            BuyerRequest request)
        {
            result.RequestId = request.Id;
            result.CropId = request.CropId;
            result.GradeId = request.GradeId;
            result.CropName = request.Grade?.Crop?.Name ?? "";
            result.GradeCode = request.Grade?.Code ?? "";
            result.RequestedG = request.RequestedG;
            result.DeliveryStartUtc = request.DeliveryStartUtc;
            result.DeliveryEndUtc = request.DeliveryEndUtc;
            result.Status = request.Status;
            result.Revision = request.Revision;
            result.AssignedCoordinatorId = request.AssignedCoordinatorId;
            result.SubmittedAtUtc = request.SubmittedAtUtc;
            result.Etag = MarketplaceHttp.Tag(request.Version);
        }

        private static LotSummaryDto PublicLot(Lot lot)
        {
            return new LotSummaryDto
            {
                LotId = lot.Id,
                CropId = lot.CropId,
                GradeId = lot.GradeId,
                CropName = lot.Grade?.Crop?.Name ?? "",
                GradeCode = lot.Grade?.Code ?? "",
                FarmLabel = lot.Farmer?.DisplayName ?? "",
                AvailableG = lot.AvailableG,
                PricePerKg = lot.PricePerKg,
                PaymentTerm = lot.PaymentTerm,
                AdvancePercent = lot.AdvancePercent,
                PickupStartUtc = lot.PickupStartUtc,
                PickupEndUtc = lot.PickupEndUtc,
                PublicationState = lot.PublicationState
            };
        }

        private static CommandException Missing()
        {
            return new CommandException(
                404,
                "request_not_found",
                "The request was not found.");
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