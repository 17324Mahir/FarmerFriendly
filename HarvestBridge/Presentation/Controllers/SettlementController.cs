using AutoMapper;
using HarvestBridge.Application.Services;
using HarvestBridge.Presentation.Authorization;
using HarvestBridge.Presentation.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Presentation.Controllers
{
    [ApiController]
    [Route("api/v1/orders/{orderId:long}/settlement")]
    public class SettlementController : ControllerBase
    {
        private readonly SettlementService _service;
        private readonly IMapper _mapper;

        public SettlementController(SettlementService service, IMapper mapper)
        {
            _service = service;
            _mapper = mapper;
        }

        // GET /api/v1/orders/{orderId}/settlement
        [HttpGet]
        [Authorize(Roles = AppRoles.BuyerOrCoordinator)]
        public async Task<IActionResult> Get(long orderId)
        {
            // Ownership check (own order / assigned coordinator) is inside the service
            var result = await _service.GetAsync(orderId, User.GetUserId());

            if (!result.IsSuccess)
                return Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);

            return Ok(_mapper.Map<SettlementResponse>(result.Data));
        }
    }
}