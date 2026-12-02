using Mediator;

namespace GhaylStack.Modules.Billing.Contracts.v1.Wallets;

public sealed record CreateTopupRequestCommand(decimal Amount, string? Note, string? Currency = null) : ICommand<Guid>;
