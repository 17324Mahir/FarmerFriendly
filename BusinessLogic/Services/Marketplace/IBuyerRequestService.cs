using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Marketplace
{
    public interface IBuyerRequestService
    {
        Task<object> ListAsync(
            CurrentActor actor,
            string? cursor,
            int? linkedBuyerId,
            CancellationToken cancellationToken);

        Task<CommandResponse> ReadAsync(
            long requestId,
            int? linkedBuyerId,
            CurrentActor actor,
            CancellationToken cancellationToken);

        Task<CommandResponse> CreateAsync(
            CreateRequestDto input,
            CurrentActor actor,
            IReadOnlyList<string?> submissionHeaders,
            CancellationToken cancellationToken);

        Task<CommandResponse> AmendAsync(
            long requestId,
            int? linkedBuyerId,
            UpdateRequestDto input,
            CurrentActor actor,
            IReadOnlyList<string?> submissionHeaders,
            IReadOnlyList<string?> versionHeaders,
            CancellationToken cancellationToken);

        Task<CommandResponse> CancelAsync(
            long requestId,
            int? linkedBuyerId,
            CurrentActor actor,
            IReadOnlyList<string?> submissionHeaders,
            IReadOnlyList<string?> versionHeaders,
            CancellationToken cancellationToken);
    }
}