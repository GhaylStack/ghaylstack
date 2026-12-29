using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Users;

public sealed class UserImageValidator : AbstractValidator<FileUploadRequest>
{
    private const int BytesPerMiB = 1024 * 1024;

    public UserImageValidator(IStringLocalizer<SharedResources> localizer)
        : this(FileType.Image, localizer)
    {
    }

    public UserImageValidator(FileType fileType, IStringLocalizer<SharedResources> localizer)
    {
        var policy = FileTypeMetadata.GetRules(fileType);
        var extensions = policy.AllowedExtensions;
        int maxBytes = checked(policy.MaxSizeInMB * BytesPerMiB);

        RuleFor(upload => upload.FileName)
            .NotEmpty()
            .Must(name => name is not null && extensions.Any(ext => name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
            .WithMessage(_ => localizer["Validation.AllowedExtensions", string.Join(", ", extensions)]);

        RuleFor(upload => upload.Data)
            .NotEmpty()
            .Must(bytes => bytes is null || bytes.Count <= maxBytes)
            .WithMessage(_ => localizer["Validation.MaxFileSize", policy.MaxSizeInMB]);

        RuleFor(upload => upload)
            .Must(HeaderMatches)
            .WithMessage(upload => localizer["Validation.FileContentMismatch", Path.GetExtension(upload.FileName)])
            .WithName(nameof(FileUploadRequest.Data))
            .When(upload => !string.IsNullOrWhiteSpace(upload.FileName) && upload.Data is { Count: > 0 });
    }

    private static bool HeaderMatches(FileUploadRequest upload) =>
        FileSignatures.Matches(Path.GetExtension(upload.FileName), upload.Data);
}
