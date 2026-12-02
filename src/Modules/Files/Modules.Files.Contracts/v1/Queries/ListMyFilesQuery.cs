using System.Collections.ObjectModel;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using Mediator;

namespace GhaylStack.Modules.Files.Contracts.v1.Queries;

public sealed record ListMyFilesQuery(int Page = 1, int PageSize = 20) : IQuery<ReadOnlyCollection<FileAssetDto>>;
