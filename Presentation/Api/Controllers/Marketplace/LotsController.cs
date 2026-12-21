
using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HarvestBridge.Controllers
{
    public class EmptyLotBody
    {
    }

    [ApiController]
    [Route("api/v1")]
    [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
    public class LotsController : ControllerBase
    {
        private readonly ILotService _lots;

        public LotsController(ILotService lots)
        {
            _lots = lots;
        }

        [HttpGet("crops")]
        [AllowAnonymous]
        public async Task<IActionResult> Crops(CancellationToken cancellationToken) =>
            Ok(await _lots.ListActiveCropsAsync(cancellationToken));

        [HttpPost("lots")]
        [Authorize(Policy = ParticipantRoles.Farmer)]
        public async Task<IActionResult> Publish(
            [FromBody] PublishLotDto input,
            CancellationToken cancellationToken)
        {
            return Result(await _lots.PublishAsync(
                input,
                Actor,
                SubmissionHeaders,
                cancellationToken));
        }

        [HttpGet("lots")]
        [AllowAnonymous]
        public async Task<IActionResult> Catalogue(
            [FromQuery] LotQueryDto query,
            CancellationToken cancellationToken)
        {
            return Ok(await _lots.ListPublishedAsync(
                query,
                cancellationToken));
        }

        [HttpGet("lots/{lotId:long:min(1)}")]
        [AllowAnonymous]
        public async Task<IActionResult> Read(
            long lotId,
            CancellationToken cancellationToken)
        {
            return Result(await _lots.ReadAsync(
                lotId,
                CurrentActor.From(User),
                cancellationToken));
        }

        [HttpGet("farmers/{farmerId:int:min(1)}/lots")]
        [Authorize(Policy = ParticipantRoles.Farmer)]
        public async Task<IActionResult> FarmerLots(
            int farmerId,
            [FromQuery] string? cursor,
            CancellationToken cancellationToken)
        {
            return Ok(await _lots.ListFarmerAsync(
                farmerId,
                Actor,
                cursor,
                cancellationToken));
        }

        [HttpGet("farmers/{farmerId:int:min(1)}/lots/{lotId:long:min(1)}")]
        [Authorize(Policy = ParticipantRoles.Farmer)]
        public async Task<IActionResult> FarmerLot(
            int farmerId,
            long lotId,
            CancellationToken cancellationToken)
        {
            return Result(await _lots.ReadFarmerAsync(
                farmerId,
                lotId,
                Actor,
                cancellationToken));
        }

        [HttpPatch("lots/{lotId:long:min(1)}")]
        [Authorize(Policy = ParticipantRoles.Farmer)]
        public async Task<IActionResult> Edit(
            long lotId,
            [FromBody] EditLotDto input,
            CancellationToken cancellationToken)
        {
            return Result(await _lots.EditAsync(
                lotId,
                null,
                input,
                Actor,
                SubmissionHeaders,
                VersionHeaders,
                cancellationToken));
        }

        [HttpPatch("farmers/{farmerId:int:min(1)}/lots/{lotId:long:min(1)}")]
        [Authorize(Policy = ParticipantRoles.Farmer)]
        public async Task<IActionResult> EditLinked(
            int farmerId,
            long lotId,
            [FromBody] EditLotDto input,
            CancellationToken cancellationToken)
        {
            return Result(await _lots.EditAsync(
                lotId,
                farmerId,
                input,
                Actor,
                SubmissionHeaders,
                VersionHeaders,
                cancellationToken));
        }

        [HttpPost("lots/{lotId:long:min(1)}/withdraw")]
        [Authorize(Policy = ParticipantRoles.Farmer)]
        public async Task<IActionResult> Withdraw(
            long lotId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)]
            EmptyLotBody? body,
            CancellationToken cancellationToken)
        {
            return Result(await _lots.WithdrawAsync(
                lotId,
                null,
                Actor,
                SubmissionHeaders,
                VersionHeaders,
                cancellationToken));
        }

        [HttpPost("farmers/{farmerId:int:min(1)}/lots/{lotId:long:min(1)}/withdraw")]
        [Authorize(Policy = ParticipantRoles.Farmer)]
        public async Task<IActionResult> WithdrawLinked(
            int farmerId,
            long lotId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)]
            EmptyLotBody? body,
            CancellationToken cancellationToken)
        {
            return Result(await _lots.WithdrawAsync(
                lotId,
                farmerId,
                Actor,
                SubmissionHeaders,
                VersionHeaders,
                cancellationToken));
        }

        private CurrentActor Actor => CurrentActor.From(User)
            ?? throw new CommandException(
                401,
                "authentication_required",
                "Sign in to continue.");

        private IReadOnlyList<string?> SubmissionHeaders =>
            Request.Headers["Idempotency-Key"];

        private IReadOnlyList<string?> VersionHeaders =>
            Request.Headers.IfMatch;

        private IActionResult Result(CommandResponse response)
        {
            if (response.Version is not null)
            {
                Response.Headers.ETag =
                    MarketplaceHttp.Tag(response.Version);
            }

            return StatusCode(response.Status, response.Body);
        }
    }
}