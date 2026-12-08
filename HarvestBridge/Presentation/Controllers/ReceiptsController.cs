using AutoMapper;
using HarvestBridge.Application.Services;
using HarvestBridge.Infrastructure.Exporters;
using HarvestBridge.Presentation.Authorization;
using HarvestBridge.Presentation.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Presentation.Controllers
{
    [ApiController]
    [Route("api/v1/orders/{orderId:long}/receipts")]
    public class ReceiptsController : ControllerBase
    {
        private readonly ReceiptService _service;
        private readonly IMapper _mapper;
        private readonly IEnumerable<AcceptanceExportCreator> _exportCreators;

        public ReceiptsController(ReceiptService service, IMapper mapper,
                                  IEnumerable<AcceptanceExportCreator> exportCreators)
        {
            _service = service;
            _mapper = mapper;
            _exportCreators = exportCreators;   // All registered formats
        }

        // POST /api/v1/orders/{orderId}/receipts
        [HttpPost]
        [Authorize(Roles = AppRoles.Buyer)]
        public async Task<IActionResult> Create(long orderId, [FromBody] CreateReceiptRequest request)
        {
            var lines = _mapper.Map<List<ReceivingLineInput>>(request.Lines);
            var result = await _service.CreateAsync(orderId, lines, User.GetUserId());

            if (!result.IsSuccess)
                return Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);

            // 201 for a new receipt, 200 for a replay
            return StatusCode(result.StatusCode, _mapper.Map<ReceiptResponse>(result.Data));
        }

        // GET /api/v1/orders/{orderId}/receipts/{receiptId}
        [HttpGet("{receiptId:long}")]
        [Authorize(Roles = AppRoles.BuyerOrCoordinator)]
        public async Task<IActionResult> Get(long orderId, long receiptId)
        {
            var result = await _service.GetAsync(orderId, receiptId, User.GetUserId());

            if (!result.IsSuccess)
                return Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);

            return Ok(_mapper.Map<ReceiptResponse>(result.Data));
        }

        // GET /api/v1/orders/{orderId}/receipts/{receiptId}/exports/{format}
        [HttpGet("{receiptId:long}/exports/{format}")]
        [Authorize(Roles = AppRoles.BuyerOrCoordinator)]
        public async Task<IActionResult> Export(long orderId, long receiptId, string format)
        {
            // Same access rules as reading the receipt.
            var result = await _service.GetAsync(orderId, receiptId, User.GetUserId());

            if (!result.IsSuccess)
                return Problem(statusCode: result.StatusCode, title: result.ErrorCode, detail: result.Message);

            // Pick the creator registered for this format.
            var creator = _exportCreators.FirstOrDefault(c =>
                c.Format.Equals(format, StringComparison.OrdinalIgnoreCase));

            if (creator == null)
                return Problem(statusCode: 400, title: "format_not_supported", detail: "Use html or csv.");

            var file = creator.Export(result.Data!);

            return file.AsAttachment
                ? File(file.Content, file.ContentType, file.FileName)   // Download (CSV)
                : File(file.Content, file.ContentType);                 // Show in browser (HTML)
        }
    }
}