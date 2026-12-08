using AutoMapper;
using HarvestBridge.Application.Services;
using HarvestBridge.Domain.Models;
using HarvestBridge.Presentation.Authorization;
using HarvestBridge.Presentation.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Presentation.Controllers
{
    [ApiController]
    [Route("api/v1/orders/{orderId:long}/payments")]
    public class PaymentsController : ControllerBase
    {
        private readonly PaymentService _service;
        private readonly IMapper _mapper;

        public PaymentsController(PaymentService service, IMapper mapper)
        {
            _service = service;
            _mapper = mapper;
        }

        // POST /api/v1/orders/{orderId}/payments
        [HttpPost]
        [Authorize(Roles = AppRoles.Coordinator)]
        public async Task<IActionResult> Create(long orderId, [FromBody] CreatePaymentRequest request)
        {
            // DTO -> model
            var payment = _mapper.Map<Payment>(request);

            // Business rules (ownership check is inside the service)
            var result = await _service.RecordAsync(orderId, payment, User.GetUserId());

            if (!result.IsSuccess)
                return Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);

            // Model -> response DTO (201 for new, 200 for replay)
            var response = _mapper.Map<PaymentResponse>(result.Data);
            return StatusCode(result.StatusCode, response);
        }
    }
}