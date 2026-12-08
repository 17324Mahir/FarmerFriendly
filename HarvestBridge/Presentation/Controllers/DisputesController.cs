using AutoMapper;
using HarvestBridge.Application.Services;
using HarvestBridge.Presentation.Authorization;
using HarvestBridge.Presentation.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Presentation.Controllers
{
    [ApiController]
    [Route("api/v1/orders/{orderId:long}/disputes")]
    public class DisputesController : ControllerBase
    {
        private readonly DisputeService _service;
        private readonly IMapper _mapper;

        public DisputesController(DisputeService service, IMapper mapper)
        {
            _service = service;
            _mapper = mapper;
        }

        // POST /api/v1/orders/{orderId}/disputes
        [HttpPost]
        [Authorize(Roles = AppRoles.Buyer)]
        public async Task<IActionResult> Open(long orderId, [FromBody] CreateDisputeRequest request)
        {
            var result = await _service.OpenAsync(orderId,
                long.Parse(request.ReceiptId), long.Parse(request.OrderLineId),
                request.Reason, User.GetUserId());

            if (!result.IsSuccess)
                return Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);

            var response = _mapper.Map<DisputeResponse>(result.Data);
            Response.Headers.ETag = response.ETag;
            return StatusCode(201, response);
        }

        // GET /api/v1/orders/{orderId}/disputes
        [HttpGet]
        [Authorize(Roles = AppRoles.BuyerOrCoordinator)]
        public async Task<IActionResult> List(long orderId)
        {
            var result = await _service.ListAsync(orderId, User.GetUserId());

            if (!result.IsSuccess)
                return Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);

            return Ok(_mapper.Map<List<DisputeResponse>>(result.Data));
        }

        // POST /api/v1/orders/{orderId}/disputes/{disputeId}/resolve
        [HttpPost("{disputeId:long}/resolve")]
        [Authorize(Roles = AppRoles.Coordinator)]
        public async Task<IActionResult> Resolve(long orderId, long disputeId, [FromBody] ResolveDisputeRequest request)
        {
            // Read If-Match: "\"AAAAAAAAB9E=\"" -> bytes
            var ifMatch = ParseETag(Request.Headers.IfMatch.ToString());
            if (Request.Headers.IfMatch.Count > 0 && ifMatch == null)
                return Problem(statusCode: 412, title: "stale_etag", detail: "The If-Match value is not a valid ETag.");

            var result = await _service.ResolveAsync(orderId, disputeId, request.Resolution, ifMatch, User.GetUserId());

            if (!result.IsSuccess)
                return Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);

            var response = _mapper.Map<DisputeResponse>(result.Data);
            Response.Headers.ETag = response.ETag;   // New ETag after the change
            return Ok(response);
        }

        // Removes quotes (and a weak W/ prefix) and decodes Base64. Null if missing or invalid.
        private static byte[]? ParseETag(string header)
        {
            if (string.IsNullOrWhiteSpace(header))
                return null;

            var value = header.Trim();
            if (value.StartsWith("W/"))
                value = value.Substring(2);
            value = value.Trim('"');

            try
            {
                return Convert.FromBase64String(value);
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}