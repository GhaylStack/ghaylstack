using GhaylStack.Modules.Billing.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Billing.Contracts.v1.Wallets;

public sealed record GetMyWalletQuery : IQuery<WalletDto>;
