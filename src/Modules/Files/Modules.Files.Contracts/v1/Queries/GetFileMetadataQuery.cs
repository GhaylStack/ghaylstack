using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using Mediator;

namespace GhaylStack.Modules.Files.Contracts.v1.Queries;

public sealed record GetFileMetadataQuery(Guid FileAssetId) : IQuery<FileAssetDto>;
