using System.Globalization;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Framework.Web.Validation;
using Microsoft.Extensions.Localization;
using Xunit;

namespace GhaylStack.Framework.Tests.Mediator;

public sealed class PagedQueryRequestCultureTests
{
    private sealed class Query : IPagedQuery
    {
        public int? PageNumber { get; set; }
        public int? PageSize { get; set; }
        public string? Sort { get; set; }
    }

    private sealed class CultureProbe : IStringLocalizer<SharedResources>
    {
        public LocalizedString this[string name] => new(name, $"{CultureInfo.CurrentUICulture.Name}/{name}");

        public LocalizedString this[string name, params object[] arguments] =>
            new(name, $"{this[name].Value}/{Convert.ToString(Assert.Single(arguments), CultureInfo.InvariantCulture)}");

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(1, 1, 0)]
    [InlineData(1_000_000, 100, 200)]
    public void AbsentValuesAndBothInclusiveBoundsAreValid(int? number, int? size, int? sortLength)
    {
        var validator = new PagedQueryValidator<Query>(new CultureProbe());
        var input = new Query
        {
            PageNumber = number,
            PageSize = size,
            Sort = sortLength is int length ? new string('a', length) : null
        };

        Assert.Equal(1_000_000, PagedQueryValidator<Query>.MaxPageNumber);
        Assert.Empty(validator.Validate(input).Errors);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1_000_001, 101)]
    public void EachValidationUsesTheCurrentRequestCultureAndExpectedResourceArguments(int number, int size)
    {
        var validator = new PagedQueryValidator<Query>(new CultureProbe());
        var input = new Query { PageNumber = number, PageSize = size, Sort = new string('b', 201) };
        var original = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "ar", "en" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var failures = validator.Validate(input).Errors.ToDictionary(error => error.PropertyName, StringComparer.Ordinal);
                Assert.Equal($"{language}/Validation.PageNumberRange/1000000", failures[nameof(Query.PageNumber)].ErrorMessage);
                Assert.Equal($"{language}/Validation.PageSizeRange", failures[nameof(Query.PageSize)].ErrorMessage);
                Assert.Equal($"{language}/Validation.SortMaxLength", failures[nameof(Query.Sort)].ErrorMessage);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }
}
