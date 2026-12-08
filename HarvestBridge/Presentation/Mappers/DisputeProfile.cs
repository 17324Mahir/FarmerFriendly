using AutoMapper;
using HarvestBridge.Domain.Models;
using HarvestBridge.Presentation.Dtos;

namespace HarvestBridge.Presentation.Mappers
{
    // AutoMapper rules for disputes.
    public class DisputeProfile : Profile
    {
        public DisputeProfile()
        {
            CreateMap<Dispute, DisputeResponse>()
                .ForMember(d => d.Id, o => o.MapFrom(s => s.Id.ToString()))
                .ForMember(d => d.ReceiptId, o => o.MapFrom(s => s.ReceiptId.ToString()))
                .ForMember(d => d.OrderLineId, o => o.MapFrom(s => s.OrderLineId.ToString()))
                .ForMember(d => d.OpenedAtUtc, o => o.MapFrom(s =>
                    DateTime.SpecifyKind(s.OpenedAtUtc, DateTimeKind.Utc)))
                .ForMember(d => d.ResolvedAtUtc, o => o.MapFrom(s =>
                    s.ResolvedAtUtc.HasValue
                        ? DateTime.SpecifyKind(s.ResolvedAtUtc.Value, DateTimeKind.Utc)
                        : (DateTime?)null))
                // rowversion bytes -> quoted Base64 ETag, e.g. "\"AAAAAAAAB9E=\""
                .ForMember(d => d.ETag, o => o.MapFrom(s =>
                    "\"" + Convert.ToBase64String(s.Version) + "\""));
        }
    }
}