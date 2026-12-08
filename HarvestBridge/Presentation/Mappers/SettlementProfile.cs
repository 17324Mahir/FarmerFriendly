using System.Globalization;
using AutoMapper;
using HarvestBridge.Application.Services;
using HarvestBridge.Presentation.Dtos;

namespace HarvestBridge.Presentation.Mappers
{
    // AutoMapper rules for the settlement view.
    public class SettlementProfile : Profile
    {
        public SettlementProfile()
        {
            CreateMap<SettlementSummary, SettlementResponse>()
                .ForMember(d => d.Payments, o => o.AllowNull())        // Keep null for the buyer view
                .ForMember(d => d.OrderId, o => o.MapFrom(s => s.OrderId.ToString()))
                .ForMember(d => d.ReceiptId, o => o.MapFrom(s =>
                    s.ReceiptId.HasValue ? s.ReceiptId.Value.ToString() : null))
                .ForMember(d => d.InvoiceTotal, o => o.MapFrom(s =>
                    s.InvoiceTotal.HasValue ? Money(s.InvoiceTotal.Value) : null))
                .ForMember(d => d.TotalPaidIn, o => o.MapFrom(s => Money(s.TotalPaidIn)))
                .ForMember(d => d.TotalRefunded, o => o.MapFrom(s => Money(s.TotalRefunded)))
                .ForMember(d => d.Due, o => o.MapFrom(s =>
                    s.Due.HasValue ? Money(s.Due.Value) : null))
                .ForMember(d => d.Credit, o => o.MapFrom(s =>
                    s.Credit.HasValue ? Money(s.Credit.Value) : null));
            // Lines and Payments use the maps below automatically.

            CreateMap<SettlementLine, SettlementLineResponse>()
                .ForMember(d => d.OrderLineId, o => o.MapFrom(s => s.OrderLineId.ToString()))
                .ForMember(d => d.AdvanceRequired, o => o.MapFrom(s => Money(s.AdvanceRequired)))
                .ForMember(d => d.AdvancePaid, o => o.MapFrom(s => Money(s.AdvancePaid)))
                .ForMember(d => d.AdvanceOutstanding, o => o.MapFrom(s => Money(s.AdvanceOutstanding)));
        }

        // BDT as a string with 2 decimals, e.g. "4500.00"
        private static string Money(decimal value) =>
            value.ToString("0.00", CultureInfo.InvariantCulture);
    }
}