using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Controllers;

[ApiController]
[Authorize(Roles = ParticipantRoles.Buyer + "," + ParticipantRoles.Coordinator)]
[Route("api/v1/orders")]
public sealed class OrdersController(OrdersService orders) : SalesApiController
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await orders.ListAsync(Actor, cursor, ct));

    [HttpGet("{id:long:min(1)}")]
    public async Task<IActionResult> Detail(long id, CancellationToken ct) =>
        Ok(await orders.DetailAsync(Actor, id, ct));

    [HttpGet("{id:long:min(1)}/milestones")]
    public async Task<IActionResult> Milestones(long id, CancellationToken ct) =>
        Ok(await orders.MilestonesAsync(Actor, id, ct));
}
