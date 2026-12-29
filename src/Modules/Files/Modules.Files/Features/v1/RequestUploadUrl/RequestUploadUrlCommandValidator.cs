using System.Linq.Expressions;
using FluentValidation;
using GhaylStack.Modules.Files.Contracts.v1.Commands;

namespace GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;

public sealed class RequestUploadUrlCommandValidator : AbstractValidator<RequestUploadUrlCommand>
{
    public RequestUploadUrlCommandValidator()
    {
        RequireText(upload => upload.OwnerType, 64);
        RequireText(upload => upload.FileName, 260);
        RequireText(upload => upload.ContentType, 128);
        RuleFor(upload => upload.SizeBytes).GreaterThan(0L);
        RuleFor(upload => upload.Category).NotEmpty();
        RuleFor(upload => upload.Visibility).IsInEnum();
    }

    private void RequireText(Expression<Func<RequestUploadUrlCommand, string>> field, int limit) =>
        RuleFor(field).NotEmpty().MaximumLength(limit);
}
