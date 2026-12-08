using System.Globalization;
using AutoMapper;
using HarvestBridge.Domain.Models;
using HarvestBridge.Presentation.Dtos;

namespace HarvestBridge.Presentation.Mappers
{
    // AutoMapper rules for payment DTOs.
    public class PaymentProfile : Profile
    {
        public PaymentProfile()
        {
            // Request DTO -> Payment model
            CreateMap<CreatePaymentRequest, Payment>()
                // These are set by the service, not taken from the request
                .ForMember(d => d.Id, o => o.Ignore())
                .ForMember(d => d.CooperativeId, o => o.Ignore())
                .ForMember(d => d.OrderId, o => o.Ignore())
                .ForMember(d => d.RecordedBy, o => o.Ignore())
                .ForMember(d => d.RecordedAtUtc, o => o.Ignore())
                // Conversions
                .ForMember(d => d.Kind, o => o.MapFrom(s => s.Kind!.Value))
                .ForMember(d => d.Method, o => o.MapFrom(s => s.Method!.Value))
                .ForMember(d => d.Amount, o => o.MapFrom(s =>
                    decimal.Parse(s.Amount, CultureInfo.InvariantCulture)))
                .ForMember(d => d.Reference, o => o.MapFrom(s => s.Reference.Trim()))
                .ForMember(d => d.OrderLineId, o => o.MapFrom(s =>
                    string.IsNullOrEmpty(s.OrderLineId) ? (long?)null : long.Parse(s.OrderLineId)))
                .ForMember(d => d.OccurredAtUtc, o => o.MapFrom(s => s.OccurredAtUtc!.Value));

            // Payment model -> response DTO
            CreateMap<Payment, PaymentResponse>()
                .ForMember(d => d.Id, o => o.MapFrom(s => s.Id.ToString()))
                .ForMember(d => d.OrderId, o => o.MapFrom(s => s.OrderId.ToString()))
                .ForMember(d => d.OrderLineId, o => o.MapFrom(s =>
                    s.OrderLineId.HasValue ? s.OrderLineId.Value.ToString() : null))
                .ForMember(d => d.Amount, o => o.MapFrom(s =>
                    s.Amount.ToString("0.00", CultureInfo.InvariantCulture)))
                // Mark as UTC so JSON shows the trailing "Z"
                .ForMember(d => d.OccurredAtUtc, o => o.MapFrom(s =>
                    DateTime.SpecifyKind(s.OccurredAtUtc, DateTimeKind.Utc)))
                .ForMember(d => d.RecordedAtUtc, o => o.MapFrom(s =>
                    DateTime.SpecifyKind(s.RecordedAtUtc, DateTimeKind.Utc)));
        }
    }
}