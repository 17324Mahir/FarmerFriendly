using System.Globalization;
using AutoMapper;
using HarvestBridge.Application.Services;
using HarvestBridge.Domain.Models;
using HarvestBridge.Presentation.Dtos;

namespace HarvestBridge.Presentation.Mappers
{
    // AutoMapper rules for receipts.
    public class ReceiptProfile : Profile
    {
        public ReceiptProfile()
        {
            // Request line -> service input (strings to numbers, clean the note)
            CreateMap<ReceiptLineRequest, ReceivingLineInput>()
                .ForMember(d => d.OrderLineId, o => o.MapFrom(s => long.Parse(s.OrderLineId)))
                .ForMember(d => d.DeliveredG, o => o.MapFrom(s => long.Parse(s.DeliveredG)))
                .ForMember(d => d.AcceptedG, o => o.MapFrom(s => long.Parse(s.AcceptedG)))
                .ForMember(d => d.DiscrepancyNote, o => o.MapFrom(s =>
                    string.IsNullOrWhiteSpace(s.DiscrepancyNote) ? null : s.DiscrepancyNote.Trim()));

            // Receipt model -> response
            CreateMap<Receipt, ReceiptResponse>()
                .ForMember(d => d.Id, o => o.MapFrom(s => s.Id.ToString()))
                .ForMember(d => d.OrderId, o => o.MapFrom(s => s.OrderId.ToString()))
                .ForMember(d => d.IssuedAtUtc, o => o.MapFrom(s =>
                    DateTime.SpecifyKind(s.IssuedAtUtc, DateTimeKind.Utc)))
                .ForMember(d => d.ProduceTotal, o => o.MapFrom(s => Money(s.ProduceTotal)))
                .ForMember(d => d.FreightTotal, o => o.MapFrom(s => Money(s.FreightTotal)))
                .ForMember(d => d.StorageTotal, o => o.MapFrom(s => Money(s.StorageTotal)))
                .ForMember(d => d.InvoiceTotal, o => o.MapFrom(s => Money(s.InvoiceTotal)))
                .ForMember(d => d.NetPaidAtIssue, o => o.MapFrom(s => Money(s.NetPaidAtIssue)))
                .ForMember(d => d.DueAtIssue, o => o.MapFrom(s => Money(s.DueAtIssue)))
                .ForMember(d => d.CreditAtIssue, o => o.MapFrom(s => Money(s.CreditAtIssue)));

            // Receipt line -> response line (rejected and short are derived)
            CreateMap<ReceiptLine, ReceiptLineResponse>()
                .ForMember(d => d.OrderLineId, o => o.MapFrom(s => s.OrderLineId.ToString()))
                .ForMember(d => d.DispatchedG, o => o.MapFrom(s => s.DispatchedG.ToString()))
                .ForMember(d => d.DeliveredG, o => o.MapFrom(s => s.DeliveredG.ToString()))
                .ForMember(d => d.AcceptedG, o => o.MapFrom(s => s.AcceptedG.ToString()))
                .ForMember(d => d.RejectedG, o => o.MapFrom(s => (s.DeliveredG - s.AcceptedG).ToString()))
                .ForMember(d => d.ShortG, o => o.MapFrom(s => (s.DispatchedG - s.DeliveredG).ToString()))
                .ForMember(d => d.PricePerKg, o => o.MapFrom(s => Money(s.PricePerKg)))
                .ForMember(d => d.AcceptedValue, o => o.MapFrom(s => Money(s.AcceptedValue)))
                .ForMember(d => d.FreightShare, o => o.MapFrom(s => Money(s.FreightShare)))
                .ForMember(d => d.StorageShare, o => o.MapFrom(s => Money(s.StorageShare)))
                .ForMember(d => d.AdvancePaidAtIssue, o => o.MapFrom(s => Money(s.AdvancePaidAtIssue)));
        }

        private static string Money(decimal value) =>
            value.ToString("0.00", CultureInfo.InvariantCulture);
    }
}