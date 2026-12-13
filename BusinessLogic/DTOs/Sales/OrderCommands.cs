using System.ComponentModel.DataAnnotations;

namespace HarvestBridge.BLL.DTOs.Sales;

public sealed record ConfirmCommand([Range(1, int.MaxValue)] int Round);
public sealed record CancelCommand([Required, MaxLength(500)] string Reason);
public sealed record ResolutionEvidence([Range(1, long.MaxValue)] long OrderLineId, [Required, MaxLength(32)] string Kind);
public sealed record ResolutionCommand([Required, MaxLength(500)] string Reason, [Required, MaxLength(240)] string Action,
    [Required] ResolutionEvidence Evidence);
