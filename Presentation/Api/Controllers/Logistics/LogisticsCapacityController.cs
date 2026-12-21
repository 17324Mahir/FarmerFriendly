
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Services.Logistics;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Controllers;

[ApiController]
[Route("api/v1")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class LogisticsCapacityController(ILogisticsCapacityService service) : ControllerBase
{
    [HttpGet("providers")]
    public async Task<IActionResult> Providers(CancellationToken ct) =>
        Ok(await service.ProvidersAsync(Actor, ct));

    [HttpGet("drivers")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> Drivers([FromQuery] long? providerId, [FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await service.DriversAsync(Actor, providerId, cursor, ct));

    [HttpGet("vehicles")]
    public async Task<IActionResult> Vehicles([FromQuery] long? providerId, [FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await service.VehiclesAsync(Actor, providerId, cursor, ct));

    [HttpPost("vehicles")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> CreateVehicle(VehicleInput input, CancellationToken ct) =>
        Result(await service.CreateVehicleAsync(input, Actor, Keys, ct));

    [HttpGet("storage-profiles")]
    public async Task<IActionResult> Profiles([FromQuery] long? providerId, [FromQuery] long? cropId,
        [FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await service.ProfilesAsync(Actor, providerId, cropId, cursor, ct));

    [HttpPost("storage-profiles")]
    [Authorize(Policy = ParticipantRoles.StorageOperator)]
    public async Task<IActionResult> CreateProfile(StorageProfileInput input, CancellationToken ct) =>
        Result(await service.CreateProfileAsync(input, Actor, Keys, ct));

    [HttpGet("trips")]
    public async Task<IActionResult> Trips([FromQuery] TripQueryDto query, CancellationToken ct) =>
        Ok(await service.TripsAsync(query, Actor, ct));

    [HttpGet("trips/{id:long:min(1)}")]
    public async Task<IActionResult> Trip(long id, CancellationToken ct) =>
        Result(await service.TripAsync(id, Actor, ct));

    [HttpPost("trips")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> CreateTrip(TripInput input, CancellationToken ct) =>
        Result(await service.CreateTripAsync(input, Actor, Keys, ct));

    [HttpPatch("trips/{id:long:min(1)}")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> EditTrip(long id, TripInput input, CancellationToken ct) =>
        Result(await service.EditTripAsync(id, input, Actor, Keys, Tags, ct));

    [HttpGet("trips/{id:long:min(1)}/fare-requests")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> FareRequests(long id, [FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await service.FareRequestsAsync(id, Actor, cursor, ct));

    [HttpPost("trips/{id:long:min(1)}/fare-offers")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> ApproveFare(long id, FareOfferInput input, CancellationToken ct) =>
        Result(await service.ApproveFareAsync(id, input, Actor, Keys, ct));

    [HttpGet("trips/{id:long:min(1)}/manifest")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> Manifest(long id, [FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await service.ManifestAsync(id, Actor, cursor, ct));

    [HttpGet("storage-bays")]
    public async Task<IActionResult> Bays([FromQuery] BayQueryDto query, CancellationToken ct) =>
        Ok(await service.BaysAsync(query, Actor, ct));

    [HttpPost("storage-bays")]
    [Authorize(Policy = ParticipantRoles.StorageOperator)]
    public async Task<IActionResult> CreateBay(StorageBayInput input, CancellationToken ct) =>
        Result(await service.CreateBayAsync(input, Actor, Keys, ct));

    [HttpPatch("storage-bays/{id:long:min(1)}")]
    [Authorize(Policy = ParticipantRoles.StorageOperator)]
    public async Task<IActionResult> EditBay(long id, StorageBayInput input, CancellationToken ct) =>
        Result(await service.EditBayAsync(id, input, Actor, Keys, Tags, ct));

    [HttpPut("storage-bays/{id:long:min(1)}/days/{date}")]
    [Authorize(Policy = ParticipantRoles.StorageOperator)]
    public async Task<IActionResult> PutDay(long id, string date, BayDayInput input, CancellationToken ct) =>
        Result(await service.PutDayAsync(id, CapacityRules.Date(date, "service day"), input, Actor,
            Keys, Tags, Request.Headers.IfNoneMatch, ct));

    [HttpGet("storage-bays/{id:long:min(1)}/arrivals")]
    [Authorize(Policy = ParticipantRoles.StorageOperator)]
    public async Task<IActionResult> Arrivals(long id, [FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await service.ArrivalsAsync(id, Actor, cursor, ct));

    private CurrentActor Actor => CurrentActor.From(User) ??
        throw new CommandException(401, "authentication_required", "Sign in to continue.");

    private IReadOnlyList<string?> Keys => Request.Headers["Idempotency-Key"];
    private IReadOnlyList<string?> Tags => Request.Headers.IfMatch;

    private IActionResult Result(CommandResponse response)
    {
        if (response.Version is not null)
            Response.Headers.ETag = MarketplaceHttp.Tag(response.Version);

        return StatusCode(response.Status, response.Body);
    }
}
