using System;
using System.IO;
using System.Linq;
using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Users;

public sealed class UserImageValidator : AbstractValidator<FileUploadRequest>
{
    public UserImageValidator(IStringLocalizer<SharedResources> localizer)
        : this(FileType.Image, localizer)
    {
    }

    public UserImageValidator(FileType fileType, IStringLocalizer<SharedResources> localizer)
    {
        var policy = FileTypeMetadata.GetRules(fileType);
        var maxBytes = checked(policy.MaxSizeInMB * 1024 * 1024);
        var suffixes = policy.AllowedExtensions;

        RuleFor(upload => upload.FileName)
            .NotEmpty()
            .Must(name => name is not null &&
                suffixes.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
            .WithMessage(_ => localizer["Validation.AllowedExtensions", string.Join(", ", suffixes)]);

        RuleFor(upload => upload.Data)
            .NotEmpty()
            .Must(data => data is null || data.Count <= maxBytes)
            .WithMessage(_ => localizer["Validation.MaxFileSize", policy.MaxSizeInMB]);

        // Keep the entire request as the attempted value for a signature failure.
        RuleFor(upload => upload)
            .Must(upload => FileSignatures.Matches(Path.GetExtension(upload.FileName), upload.Data))
            .WithName(nameof(FileUploadRequest.Data))
            .WithMessage(upload => localizer["Validation.FileContentMismatch", Path.GetExtension(upload.FileName)])
            .When(upload => !string.IsNullOrWhiteSpace(upload.FileName) && upload.Data is { Count: > 0 });
    }
}
