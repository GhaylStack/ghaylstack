using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using Xunit;

namespace GhaylStack.Framework.Tests.Web;

public sealed class CommandFieldRegistrationTests
{
    private sealed record Input(Guid Reference, string? Caption);

    [Fact]
    public void MissingValidatorIsReportedBeforeOtherInvalidArguments()
    {
        Assert.Throws<ArgumentNullException>("validator", () => CommandFields.RequireId<Input>(null!, null!));
        Assert.Throws<ArgumentNullException>("validator", () => CommandFields.RequireText<Input>(null!, null!, 0));
    }

    [Fact]
    public void MissingSelectorDoesNotRegisterAPartialRule()
    {
        var rules = new InlineValidator<Input>();

        Assert.Throws<ArgumentNullException>("property", () => CommandFields.RequireId(rules, null!));
        Assert.Throws<ArgumentNullException>("property", () => CommandFields.RequireText(rules, null!, -1));

        Assert.Empty(rules.CreateDescriptor().Rules);
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task InvalidLimitLeavesExistingRulesIntact(int limit)
    {
        var rules = new InlineValidator<Input>();
        CommandFields.RequireId(rules, item => item.Reference);
        var original = Assert.Single(rules.CreateDescriptor().Rules);

        Assert.Throws<ArgumentOutOfRangeException>("maximumLength",
            () => CommandFields.RequireText(rules, item => item.Caption, limit));

        Assert.Same(original, Assert.Single(rules.CreateDescriptor().Rules));
        var result = await rules.ValidateAsync(new Input(Guid.Empty, null), TestContext.Current.CancellationToken);
        var failure = Assert.Single(result.Errors);
        Assert.Equal(nameof(Input.Reference), failure.PropertyName);
        Assert.Equal("NotEmptyValidator", failure.ErrorCode);
    }

    [Theory]
    [InlineData(null, false, "NotEmptyValidator")]
    [InlineData("", false, "NotEmptyValidator")]
    [InlineData(" ", false, "NotEmptyValidator")]
    [InlineData("ع", true, null)]
    [InlineData("AB", false, "MaximumLengthValidator")]
    public async Task SmallestLimitKeepsNativeErrors(string? text, bool valid, string? code)
    {
        var rules = new InlineValidator<Input>();
        CommandFields.RequireText(rules, item => item.Caption, 1);

        Assert.Single(rules.CreateDescriptor().Rules);
        var result = await rules.ValidateAsync(new Input(Guid.Empty, text), TestContext.Current.CancellationToken);
        Assert.Equal(valid, result.IsValid);
        if (valid)
        {
            Assert.Empty(result.Errors);
            return;
        }

        var failure = Assert.Single(result.Errors);
        Assert.Equal(nameof(Input.Caption), failure.PropertyName);
        Assert.Equal(code, failure.ErrorCode);
    }

    [Fact]
    public async Task OmittedLimitRequiresTextWithoutTruncatingIt()
    {
        var rules = new InlineValidator<Input>();
        CommandFields.RequireText(rules, item => item.Caption);
        var token = TestContext.Current.CancellationToken;
        var blank = await rules.ValidateAsync(new Input(Guid.Empty, " "), token);
        Assert.Equal("NotEmptyValidator", Assert.Single(blank.Errors).ErrorCode);
        var large = await rules.ValidateAsync(new Input(Guid.Empty, new string('a', 65_537)), token);
        Assert.Empty(large.Errors);
    }
}
