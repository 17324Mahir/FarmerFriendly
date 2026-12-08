using System.Globalization;
using AutoMapper;
using HarvestBridge.Domain.Models;
using HarvestBridge.Presentation.Dtos;

namespace HarvestBridge.Presentation.Mappers
{
    public class CancellationProfile : Profile
    {
        public CancellationProfile()
        {
            CreateMap<Cancellation, CancellationResponse>()
                .ForMember(d => d.OrderId, o => o.MapFrom(s => s.OrderId.ToString()))
                .ForMember(d => d.RecordedAtUtc, o => o.MapFrom(s =>
                    DateTime.SpecifyKind(s.RecordedAtUtc, DateTimeKind.Utc)))
                .ForMember(d => d.RefundableAtCancellation, o => o.MapFrom(s =>
                    s.RefundableAtCancellation.ToString("0.00", CultureInfo.InvariantCulture)));
        }
    }
}