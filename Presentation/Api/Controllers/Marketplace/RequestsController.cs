using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HarvestBridge.Controllers
{
    public class EmptyRequestBody
    {
    }

    [ApiController]
    [Route("api/v1")]
    [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
    public class RequestsController : ControllerBase
    {
        private readonly IBuyerRequestService _requests;

        public RequestsController(IBuyerRequestService requests)
        {
            _requests = requests;
        }

        [HttpPost("requests")]
        [Authorize(Policy = ParticipantRoles.Buyer)]
        public async Task<IActionResult> Create(
            [FromBody] CreateRequestDto input,
            CancellationToken cancellationToken)
        {
            return Result(await _requests.CreateAsync(
                input,
                Actor,
                SubmissionHeaders,
                cancellationToken));
        }

        [HttpGet("requests")]
        [Authorize(Roles = "Buyer,Coordinator")]
        public async Task<IActionResult> List(
            [FromQuery] string? cursor,
            CancellationToken cancellationToken)
        {
            return Ok(await _requests.ListAsync(
                Actor,
                cursor,
                null,
                cancellationToken));
        }

        [HttpGet("buyers/{buyerId:int:min(1)}/requests")]
        [Authorize(Policy = ParticipantRoles.Buyer)]
        public async Task<IActionResult> BuyerList(
            int buyerId,
            [FromQuery] string? cursor,
            CancellationToken cancellationToken)
        {
            return Ok(await _requests.ListAsync(
                Actor,
                cursor,
                buyerId,
                cancellationToken));
        }

        [HttpGet("requests/{requestId:long:min(1)}")]
        [Authorize(Roles = "Buyer,Coordinator")]
        public async Task<IActionResult> Read(
            long requestId,
            CancellationToken cancellationToken)
        {
            return Result(await _requests.ReadAsync(
                requestId,
                null,
                Actor,
                cancellationToken));
        }

        [HttpGet("buyers/{buyerId:int:min(1)}/requests/{requestId:long:min(1)}")]
        [Authorize(Roles = "Buyer,Coordinator")]
        public async Task<IActionResult> ReadLinked(
            int buyerId,
            long requestId,
            CancellationToken cancellationToken)
        {
            return Result(await _requests.ReadAsync(
                requestId,
                buyerId,
                Actor,
                cancellationToken));
        }

        [HttpPatch("requests/{requestId:long:min(1)}")]
        [Authorize(Policy = ParticipantRoles.Buyer)]
        public async Task<IActionResult> Amend(
            long requestId,
            [FromBody] UpdateRequestDto input,
            CancellationToken cancellationToken)
        {
            return Result(await _requests.AmendAsync(
                requestId,
                null,
                input,
                Actor,
                SubmissionHeaders,
                VersionHeaders,
                cancellationToken));
        }

        [HttpPatch("buyers/{buyerId:int:min(1)}/requests/{requestId:long:min(1)}")]
        [Authorize(Policy = ParticipantRoles.Buyer)]
        public async Task<IActionResult> AmendLinked(
            int buyerId,
            long requestId,
            [FromBody] UpdateRequestDto input,
            CancellationToken cancellationToken)
        {
            return Result(await _requests.AmendAsync(
                requestId,
                buyerId,
                input,
                Actor,
                SubmissionHeaders,
                VersionHeaders,
                cancellationToken));
        }

        [HttpPost("requests/{requestId:long:min(1)}/cancel")]
        [Authorize(Policy = ParticipantRoles.Buyer)]
        public async Task<IActionResult> Cancel(
            long requestId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)]
            EmptyRequestBody? body,
            CancellationToken cancellationToken)
        {
            return Result(await _requests.CancelAsync(
                requestId,
                null,
                Actor,
                SubmissionHeaders,
                VersionHeaders,
                cancellationToken));
        }

        [HttpPost("buyers/{buyerId:int:min(1)}/requests/{requestId:long:min(1)}/cancel")]
        [Authorize(Policy = ParticipantRoles.Buyer)]
        public async Task<IActionResult> CancelLinked(
            int buyerId,
            long requestId,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)]
            EmptyRequestBody? body,
            CancellationToken cancellationToken)
        {
            return Result(await _requests.CancelAsync(
                requestId,
                buyerId,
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