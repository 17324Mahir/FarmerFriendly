using AutoMapper;
using HarvestBridge.Application.Services;
using HarvestBridge.Presentation.Authorization;
using HarvestBridge.Presentation.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Presentation.Controllers
{
    // Demo-only endpoints that play the Logistics and Sales modules for testing.
    [ApiController]
    [Route("api/v1/demo")]
    public class DemoController : ControllerBase
    {
        private readonly DemoLogisticsService _logistics;
        private readonly CancellationService _cancellations;
        private readonly IMapper _mapper;

        public DemoController(DemoLogisticsService logistics, CancellationService cancellations, IMapper mapper)
        {
            _logistics = logistics;
            _cancellations = cancellations;
            _mapper = mapper;
        }

        // POST /api/v1/demo/order-lines/{orderLineId}/collect  (uses the advance gate)
        // Demo only: no login needed.
        [HttpPost("order-lines/{orderLineId:long}/collect")]
        public async Task<IActionResult> Collect(long orderLineId)
        {
            var result = await _logistics.CollectAsync(orderLineId);
            return result.IsSuccess
                ? Ok(new { message = result.Data })
                : Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);
        }

        // POST /api/v1/demo/order-lines/{orderLineId}/dispatch
        // Demo only: no login needed.
        [HttpPost("order-lines/{orderLineId:long}/dispatch")]
        public async Task<IActionResult> Dispatch(long orderLineId)
        {
            var result = await _logistics.DispatchAsync(orderLineId);
            return result.IsSuccess
                ? Ok(new { message = result.Data })
                : Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);
        }

        // POST /api/v1/demo/orders/{orderId}/cancel  (uses RecordCancellation)
        [HttpPost("orders/{orderId:long}/cancel")]
        [Authorize(Roles = AppRoles.Coordinator)]
        public async Task<IActionResult> Cancel(long orderId, [FromBody] CancelOrderRequest request)
        {
            var result = await _cancellations.RecordAsync(orderId, request.Reason, User.GetUserId());

            if (!result.IsSuccess)
                return Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);

            return StatusCode(result.StatusCode, _mapper.Map<CancellationResponse>(result.Data));
        }
    }
}