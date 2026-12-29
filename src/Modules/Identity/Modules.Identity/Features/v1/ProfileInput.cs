using System.Security.Claims;
using GhaylStack.Framework.Core.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace GhaylStack.Modules.Identity.Features.v1.Users;

internal static class ProfileInput
{
    internal static string Subject(ClaimsPrincipal user)
    {
        var subject = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return string.IsNullOrEmpty(subject) ? throw new UnauthorizedException() : subject;
    }

    internal static List<string>? ExpectedVersions(IHeaderDictionary headers)
    {
        if (!headers.TryGetValue(HeaderNames.IfMatch, out var field))
        {
            return null;
        }

        if (!EntityTagHeaderValue.TryParseStrictList(field, out var tags))
        {
            throw new BadHttpRequestException("The If-Match header is not a valid entity-tag list.");
        }

        // A wildcard removes the precondition. A weak-only list cannot match a strong version.
        var stamps = new List<string>(tags.Count);
        foreach (var tag in tags)
        {
            if (tag.Equals(EntityTagHeaderValue.Any))
            {
                return null;
            }

            if (!tag.IsWeak)
            {
                stamps.Add(HeaderUtilities.RemoveQuotes(tag.Tag).ToString());
            }
        }

        return stamps;
    }
}
