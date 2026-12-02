using GhaylStack.Modules.Billing.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Billing.Contracts.v1.Invoices;

public sealed record GetInvoiceByIdQuery(Guid InvoiceId) : IQuery<InvoiceDto>;
