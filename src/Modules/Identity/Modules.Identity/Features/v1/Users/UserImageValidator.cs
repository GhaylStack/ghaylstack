using System;
using System.Collections.Generic;
using System.IO;
using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Users;

public sealed class UserImageValidator : AbstractValidator<FileUploadRequest>
{
    private readonly IStringLocalizer<SharedResources> _localizer;

    public UserImageValidator(IStringLocalizer<SharedResources> localizer)
        : this(FileType.Image, localizer)
    {
    }

    public UserImageValidator(FileType fileType, IStringLocalizer<SharedResources> localizer)
    {
        _localizer = localizer;
        var policy = FileTypeMetadata.GetRules(fileType);

        RequireFileName(policy.AllowedExtensions);
        LimitPayload(policy.MaxSizeInMB);
        CheckFileSignature();
    }

    private void RequireFileName(IReadOnlyList<string> allowed)
    {
        RuleFor(upload => upload.FileName)
            .NotEmpty()
            .Must(HasAllowedSuffix)
            .WithMessage(_ => _localizer["Validation.AllowedExtensions", string.Join(", ", allowed)]);

        bool HasAllowedSuffix(string? name)
        {
            if (name is null)
            {
                return false;
            }

            foreach (var suffix in allowed)
            {
                if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private void LimitPayload(int megabytes)
    {
        var byteLimit = checked(megabytes * 1024 * 1024);
        RuleFor(upload => upload.Data)
            .NotEmpty()
            .Must(bytes => bytes is null || bytes.Count <= byteLimit)
            .WithMessage(_ => _localizer["Validation.MaxFileSize", megabytes]);
    }

    private void CheckFileSignature()
    {
        // A suffix or size error can coexist with a mismatch. Only missing inputs disable this check.
        RuleFor(upload => upload)
            .Must(MatchesHeader)
            .WithName(nameof(FileUploadRequest.Data))
            .WithMessage(upload => _localizer["Validation.FileContentMismatch", Path.GetExtension(upload.FileName)])
            .When(CanCheckHeader);

        static bool CanCheckHeader(FileUploadRequest upload) =>
            upload.Data is { Count: > 0 } && !string.IsNullOrWhiteSpace(upload.FileName);

        static bool MatchesHeader(FileUploadRequest upload) =>
            FileSignatures.Matches(Path.GetExtension(upload.FileName), upload.Data);
    }
}
