using FluentValidation;

namespace GhaylStack.Modules.Files.Features.v1;

internal sealed class FileListPaging
{
    internal static FileListPaging Active { get; } = new(100);
    internal static FileListPaging Trash { get; } = new(200);

    private readonly int _maximumPageSize;

    private FileListPaging(int maximumPageSize) => _maximumPageSize = maximumPageSize;

    internal void Apply<TQuery>(IRuleBuilder<TQuery, int> page, IRuleBuilder<TQuery, int> pageSize)
    {
        page.GreaterThanOrEqualTo(1);
        pageSize.InclusiveBetween(1, _maximumPageSize);
    }
}
