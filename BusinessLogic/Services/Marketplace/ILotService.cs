using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Marketplace
{
    public interface ILotService
    {
        Task<IReadOnlyList<CropOptionDto>> ListActiveCropsAsync(
            CancellationToken cancellationToken = default);

        Task<CommandResponse> PublishAsync(
            PublishLotDto input,
            CurrentActor actor,
            IReadOnlyList<string?> submission,
            CancellationToken cancellationToken = default);

        Task<PageDto<LotSummaryDto>> ListPublishedAsync(
            LotQueryDto query,
            CancellationToken cancellationToken = default);

        Task<PageDto<FarmerLotDto>> ListFarmerAsync(
            int farmerId,
            CurrentActor actor,
            string? cursor,
            CancellationToken cancellationToken = default);

        Task<CommandResponse> ReadAsync(
            long lotId,
            CurrentActor? actor,
            CancellationToken cancellationToken = default);

        Task<CommandResponse> ReadFarmerAsync(
            int farmerId,
            long lotId,
            CurrentActor actor,
            CancellationToken cancellationToken = default);

        Task<CommandResponse> EditAsync(
            long lotId,
            int? farmerId,
            EditLotDto input,
            CurrentActor actor,
            IReadOnlyList<string?> submission,
            IReadOnlyList<string?> version,
            CancellationToken cancellationToken = default);

        Task<CommandResponse> WithdrawAsync(
            long lotId,
            int? farmerId,
            CurrentActor actor,
            IReadOnlyList<string?> submission,
            IReadOnlyList<string?> version,
            CancellationToken cancellationToken = default);
    }
}