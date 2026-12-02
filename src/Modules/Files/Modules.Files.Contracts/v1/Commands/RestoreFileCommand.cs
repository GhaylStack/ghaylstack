using Mediator;

namespace GhaylStack.Modules.Files.Contracts.v1.Commands;

public sealed record RestoreFileCommand(Guid FileAssetId) : ICommand<Unit>;
