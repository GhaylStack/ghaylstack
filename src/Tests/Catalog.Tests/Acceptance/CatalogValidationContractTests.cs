using System.Globalization;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using FluentValidation.Results;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using GhaylStack.Modules.Catalog.Contracts.v1.Categories;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.AddProductImage;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.RemoveProductImage;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.ReorderProductImages;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.SetProductThumbnail;
using GhaylStack.Modules.Catalog.Features.v1.Categories.CreateCategory;
using GhaylStack.Modules.Catalog.Features.v1.Products.AddProductImage;
using GhaylStack.Modules.Catalog.Features.v1.Products.RemoveProductImage;
using GhaylStack.Modules.Catalog.Features.v1.Products.ReorderProductImages;
using GhaylStack.Modules.Catalog.Features.v1.Products.SetProductThumbnail;

namespace GhaylStack.Modules.Catalog.Tests.Acceptance;

public sealed class CatalogValidationContractTests
{
    private static readonly Guid Product = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Image = new("00000000-0000-0000-0000-000000000002");
    private static readonly string BlankName = new(' ', 129);
    private static readonly string LongDescription = new('د', 1025);
    private static readonly string BlankUrl = new(' ', 2049);
    private static readonly Failure MissingProduct = Required("ProductId", Guid.Empty);
    private static readonly Failure MissingImage = Required("ImageId", Guid.Empty);
    private static readonly Failure MissingList = new("OrderedImageIds", null, "NotNullValidator");
    private static readonly Failure EmptyName = Required("Name", BlankName);
    private static readonly Failure ExcessName = Length("Name", BlankName, 128);
    private static readonly Failure ExcessDescription = Length("Description", LongDescription, 1024);
    private static readonly Failure EmptyUrl = Required("Url", BlankUrl);
    private static readonly Failure ExcessUrl = Length("Url", BlankUrl, 2048);

    [Fact]
    public void Public_validators_are_discoverable_with_their_two_ordered_rule_groups()
    {
        CheckSurface(new CreateCategoryCommandValidator(),
            "Name", ["NotEmptyValidator", "MaximumLengthValidator"], "Description", ["MaximumLengthValidator"]);
        CheckSurface(new AddProductImageCommandValidator(),
            "ProductId", ["NotEmptyValidator"], "Url", ["NotEmptyValidator", "MaximumLengthValidator"]);
        CheckSurface(new RemoveProductImageCommandValidator(),
            "ProductId", ["NotEmptyValidator"], "ImageId", ["NotEmptyValidator"]);
        CheckSurface(new ReorderProductImagesCommandValidator(),
            "ProductId", ["NotEmptyValidator"], "OrderedImageIds", ["NotNullValidator"]);
        CheckSurface(new SetProductThumbnailCommandValidator(),
            "ProductId", ["NotEmptyValidator"], "ImageId", ["NotEmptyValidator"]);

        var category = new CreateCategoryCommand("Category");
        Assert.Null(category.Description);
        Assert.Null(category.ParentCategoryId);
        var asset = Assert.Single(typeof(AddProductImageCommand).GetConstructors()).GetParameters()[1];
        Assert.Equal("FileAssetId", asset.Name);
        Assert.Equal(typeof(Guid?), asset.ParameterType);
        Assert.False(asset.IsOptional);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t")]
    [InlineData(" \u2003\r\n")]
    public async Task Category_name_requires_text_regardless_of_parent(string? name)
    {
        var validator = new CreateCategoryCommandValidator();
        foreach (var parent in new Guid?[] { null, Guid.Empty, Product })
        {
            await CheckAsync(validator, new CreateCategoryCommand(name!, null, parent), Required("Name", name));
            await CheckAsync(validator, new CreateCategoryCommand("  فئة  ", "", parent));
        }
    }

    [Theory]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    public async Task Category_name_counts_raw_utf16_units(int count)
    {
        var validator = new CreateCategoryCommandValidator();
        foreach (var name in Samples(count))
        {
            await CheckAsync(validator, new CreateCategoryCommand(name),
                count == 129 ? [Length("Name", name, 128)] : []);
        }
    }

    [Theory]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    public async Task Description_has_only_a_raw_length_limit(int count)
    {
        var validator = new CreateCategoryCommandValidator();
        foreach (var description in Samples(count).Append(new string(' ', count)))
        {
            await CheckAsync(validator, new CreateCategoryCommand("Category", description, Guid.Empty),
                count == 1025 ? [Length("Description", description, 1024)] : []);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t")]
    [InlineData(" \u00a0\r\n")]
    public async Task Adding_an_image_requires_text_even_with_an_asset(string? url)
    {
        var validator = new AddProductImageCommandValidator();
        foreach (var asset in new Guid?[] { null, Guid.Empty, Image })
        {
            await CheckAsync(validator, new AddProductImageCommand(Product, asset, url!), Required("Url", url));
            await CheckAsync(validator, new AddProductImageCommand(Product, asset, "  plain text  "));
            await CheckAsync(validator, new AddProductImageCommand(Guid.Empty, asset, "text"), MissingProduct);
        }
    }

    [Theory]
    [InlineData(2047)]
    [InlineData(2048)]
    [InlineData(2049)]
    public async Task Url_counts_raw_utf16_units_without_syntax_checks(int count)
    {
        var validator = new AddProductImageCommandValidator();
        foreach (var url in Samples(count))
        {
            Failure[] expected = count == 2049 ? [Length("Url", url, 2048)] : [];
            await CheckAsync(validator, new AddProductImageCommand(Product, null, url), expected);
            await CheckAsync(validator, new AddProductImageCommand(Product, Guid.Empty, url), expected);
        }
    }

    [Fact]
    public async Task Removal_and_thumbnail_selection_accept_equal_keys_and_reject_each_empty_key()
    {
        var remove = new RemoveProductImageCommandValidator();
        var thumbnail = new SetProductThumbnailCommandValidator();
        await CheckPairAsync(Guid.Empty, Guid.Empty, MissingProduct, MissingImage);
        await CheckPairAsync(Guid.Empty, Image, MissingProduct);
        await CheckPairAsync(Product, Guid.Empty, MissingImage);
        await CheckPairAsync(Product, Image);
        await CheckPairAsync(Product, Product);

        async Task CheckPairAsync(Guid product, Guid image, params Failure[] expected)
        {
            await CheckAsync(remove, new RemoveProductImageCommand(product, image), expected).ConfigureAwait(true);
            await CheckAsync(thumbnail, new SetProductThumbnailCommand(product, image), expected).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Reorder_accepts_any_present_list_including_empty_repeated_and_zero_keys()
    {
        var validator = new ReorderProductImagesCommandValidator();
        await CheckAsync(validator, new ReorderProductImagesCommand(Guid.Empty, null!), MissingProduct, MissingList);
        await CheckAsync(validator, new ReorderProductImagesCommand(Product, null!), MissingList);
        await CheckAsync(validator, new ReorderProductImagesCommand(Guid.Empty, []), MissingProduct);
        await CheckAsync(validator, new ReorderProductImagesCommand(Product, []));
        await CheckAsync(validator, new ReorderProductImagesCommand(Product, [Guid.Empty]));
        await CheckAsync(validator, new ReorderProductImagesCommand(Product, [Image, Image]));
        var ids = new List<Guid> { Image, Guid.Empty, Product, Image };
        await CheckAsync(validator, new ReorderProductImagesCommand(Product, ids));
        await CheckAsync(validator, new ReorderProductImagesCommand(Guid.Empty, ids), MissingProduct);
    }

    [Fact]
    public void Selecting_properties_filters_failures_without_reordering_or_rewriting_paths()
    {
        var category = new CreateCategoryCommandValidator();
        var create = new CreateCategoryCommand(BlankName, LongDescription, Guid.Empty);
        CheckSelectors(category, create, "Name", "Description", [EmptyName, ExcessName], [ExcessDescription]);
        CheckResult(category.Validate(create, o => o.IncludeProperties(x => x.ParentCategoryId)), []);

        var image = new AddProductImageCommandValidator();
        var add = new AddProductImageCommand(Guid.Empty, Guid.Empty, BlankUrl);
        CheckSelectors(image, add, "ProductId", "Url", [MissingProduct], [EmptyUrl, ExcessUrl]);
        CheckResult(image.Validate(add, o => o.IncludeProperties(x => x.FileAssetId)), []);

        CheckSelectors(new RemoveProductImageCommandValidator(), new RemoveProductImageCommand(Guid.Empty, Guid.Empty),
            "ProductId", "ImageId", [MissingProduct], [MissingImage]);
        CheckSelectors(new SetProductThumbnailCommandValidator(), new SetProductThumbnailCommand(Guid.Empty, Guid.Empty),
            "ProductId", "ImageId", [MissingProduct], [MissingImage]);
        CheckSelectors(new ReorderProductImagesCommandValidator(), new ReorderProductImagesCommand(Guid.Empty, null!),
            "ProductId", "OrderedImageIds", [MissingProduct], [MissingList]);
    }

    [Fact]
    public async Task Stop_modes_distinguish_the_first_group_from_the_first_failure()
    {
        await CheckCascadeAsync(new CreateCategoryCommandValidator(),
            new CreateCategoryCommand(BlankName, LongDescription),
            [EmptyName, ExcessName, ExcessDescription], [EmptyName, ExcessName],
            [EmptyName, ExcessDescription], [EmptyName]);
        await CheckCascadeAsync(new AddProductImageCommandValidator(),
            new AddProductImageCommand(Guid.Empty, null, BlankUrl),
            [MissingProduct, EmptyUrl, ExcessUrl], [MissingProduct],
            [MissingProduct, EmptyUrl], [MissingProduct]);
        await CheckCascadeAsync(new AddProductImageCommandValidator(),
            new AddProductImageCommand(Product, null, BlankUrl),
            [EmptyUrl, ExcessUrl], [EmptyUrl, ExcessUrl], [EmptyUrl], [EmptyUrl]);
    }

    [Fact]
    public async Task Missing_root_throws_before_returning_any_field_failures()
    {
        await CheckNullRootAsync(new CreateCategoryCommandValidator());
        await CheckNullRootAsync(new AddProductImageCommandValidator());
        await CheckNullRootAsync(new RemoveProductImageCommandValidator());
        await CheckNullRootAsync(new ReorderProductImagesCommandValidator());
        await CheckNullRootAsync(new SetProductThumbnailCommandValidator());
    }

    [Fact]
    public async Task Each_validator_reuses_current_native_messages_and_recovers_after_failure_and_cancellation()
    {
        await CheckReuseAsync(new CreateCategoryCommandValidator(),
            new CreateCategoryCommand(BlankName, LongDescription), new CreateCategoryCommand("فئة"),
            EmptyName, ExcessName, ExcessDescription);
        await CheckReuseAsync(new AddProductImageCommandValidator(),
            new AddProductImageCommand(Guid.Empty, null, BlankUrl), new AddProductImageCommand(Product, null, "صورة"),
            MissingProduct, EmptyUrl, ExcessUrl);
        await CheckReuseAsync(new RemoveProductImageCommandValidator(),
            new RemoveProductImageCommand(Guid.Empty, Guid.Empty), new RemoveProductImageCommand(Product, Image),
            MissingProduct, MissingImage);
        await CheckReuseAsync(new ReorderProductImagesCommandValidator(),
            new ReorderProductImagesCommand(Guid.Empty, null!), new ReorderProductImagesCommand(Product, [Image]),
            MissingProduct, MissingList);
        await CheckReuseAsync(new SetProductThumbnailCommandValidator(),
            new SetProductThumbnailCommand(Guid.Empty, Guid.Empty), new SetProductThumbnailCommand(Product, Image),
            MissingProduct, MissingImage);
    }

    [Fact]
    public async Task Category_pipeline_preserves_registration_order_and_forwards_only_after_success()
    {
        var first = new CreateCategoryCommandValidator { RuleLevelCascadeMode = CascadeMode.Stop };
        var second = new CreateCategoryCommandValidator();
        var pipeline = new ValidationBehavior<CreateCategoryCommand, Guid>([first, second]);
        var invalid = new CreateCategoryCommand(BlankName, LongDescription);
        var valid = new CreateCategoryCommand("Category");
        var token = TestContext.Current.CancellationToken;
        var calls = 0;

        ValueTask<Guid> Handle(CreateCategoryCommand command, CancellationToken received)
        {
            calls++;
            Assert.Same(valid, command);
            Assert.Equal(token, received);
            return ValueTask.FromResult(Product);
        }

        var failure = await Assert.ThrowsAsync<ValidationException>(async () =>
            await pipeline.Handle(invalid, Handle, token).ConfigureAwait(true));
        CheckFailures(failure.Errors.ToArray(), [EmptyName, ExcessDescription, EmptyName, ExcessName, ExcessDescription]);
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancelled.CancelAsync();
        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await pipeline.Handle(valid, Handle, cancelled.Token).ConfigureAwait(true));
        Assert.Equal(cancelled.Token, exception.CancellationToken);
        Assert.Equal(0, calls);
        Assert.Equal(Product, await pipeline.Handle(valid, Handle, token));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task A_pipeline_without_registrations_forwards_even_an_invalid_category()
    {
        var pipeline = new ValidationBehavior<CreateCategoryCommand, Guid>([]);
        var request = new CreateCategoryCommand("");
        var token = TestContext.Current.CancellationToken;
        var result = await pipeline.Handle(request, (command, received) =>
        {
            Assert.Same(request, command);
            Assert.Equal(token, received);
            return ValueTask.FromResult(Product);
        }, token);
        Assert.Equal(Product, result);
    }

    private static IEnumerable<string> Samples(int count)
    {
        yield return new string('x', count);
        yield return new string('x', count - 2) + "\U0001F680";
        yield return new string('x', count - 2) + "e\u0301";
        yield return new string('x', count - 1) + '\u200D';
        yield return new string('x', count - 1) + ' ';
        yield return " " + new string('x', count - 1);
        yield return new string('x', count - 1) + '\uD800';
    }

    private static void CheckSurface<T>(AbstractValidator<T> validator,
        string first, string[] firstChecks, string second, string[] secondChecks)
    {
        var type = validator.GetType();
        Assert.True(type.IsPublic && type.IsSealed);
        Assert.True(typeof(T).IsPublic && typeof(T).IsSealed);
        Assert.Equal(typeof(AbstractValidator<T>), type.BaseType);
        Assert.Empty(Assert.Single(type.GetConstructors()).GetParameters());
        var services = new ServiceCollection();
        services.AddValidatorsFromAssembly(type.Assembly);
        var registration = Assert.Single(services, service =>
            service.ServiceType == typeof(IValidator<T>) && service.ImplementationType == type);
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);
        Assert.Equal(CascadeMode.Continue, validator.ClassLevelCascadeMode);
        Assert.Equal(CascadeMode.Continue, validator.RuleLevelCascadeMode);
        var descriptor = validator.CreateDescriptor();
        Assert.Equal(new[] { first, second }, descriptor.Rules.Select(rule => rule.PropertyName));
        Assert.Equal(firstChecks, descriptor.GetValidatorsForMember(first).Select(v => v.Validator.Name));
        Assert.Equal(secondChecks, descriptor.GetValidatorsForMember(second).Select(v => v.Validator.Name));
    }

    private static void CheckSelectors<T>(AbstractValidator<T> validator, T command,
        string first, string second, Failure[] firstErrors, Failure[] secondErrors)
    {
        CheckResult(validator.Validate(command, o => o.IncludeProperties(first)), firstErrors);
        CheckResult(validator.Validate(command, o => o.IncludeProperties(second)), secondErrors);
        CheckResult(validator.Validate(command, o => o.IncludeProperties(second, first)), [..firstErrors, ..secondErrors]);
        CheckResult(validator.Validate(command, o => o.IncludeRulesNotInRuleSet()), [..firstErrors, ..secondErrors]);
    }

    private static async Task CheckCascadeAsync<T>(AbstractValidator<T> validator, T command, Failure[] all,
        Failure[] classStop, Failure[] ruleStop, Failure[] bothStop) where T : class
    {
        await CheckAsync(validator, command, all).ConfigureAwait(true);
        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        await CheckAsync(validator, command, classStop).ConfigureAwait(true);
        validator.RuleLevelCascadeMode = CascadeMode.Stop;
        await CheckAsync(validator, command, bothStop).ConfigureAwait(true);
        validator.ClassLevelCascadeMode = CascadeMode.Continue;
        await CheckAsync(validator, command, ruleStop).ConfigureAwait(true);
    }

    private static async Task CheckNullRootAsync<T>(AbstractValidator<T> validator) where T : class
    {
        var syncError = Assert.Throws<InvalidOperationException>(() => validator.Validate((T)null!));
        var asyncError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync((T)null!, TestContext.Current.CancellationToken)).ConfigureAwait(true);
        Assert.Contains("null model", syncError.Message, StringComparison.Ordinal);
        Assert.Equal(syncError.Message, asyncError.Message);
    }

    private static async Task CheckReuseAsync<T>(AbstractValidator<T> validator,
        T invalid, T valid, params Failure[] errors) where T : class
    {
        var token = TestContext.Current.CancellationToken;
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancelled.CancelAsync().ConfigureAwait(true);
        foreach (var command in new[] { invalid, valid })
        {
            var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => validator.ValidateAsync(command, cancelled.Token)).ConfigureAwait(true);
            Assert.Equal(cancelled.Token, cancellation.CancellationToken);
        }

        var formatting = CultureInfo.CurrentCulture;
        var messages = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var culture in new[] { "en-US", "ar-OM", "en-US" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                await CheckAsync(validator, invalid, errors).ConfigureAwait(true);
                await CheckAsync(validator, valid).ConfigureAwait(true);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = formatting;
            CultureInfo.CurrentUICulture = messages;
        }
    }

    private static async Task CheckAsync<T>(AbstractValidator<T> validator,
        T command, params Failure[] expected) where T : class
    {
        object original = command switch
        {
            CreateCategoryCommand value => value with { },
            AddProductImageCommand value => value with { },
            RemoveProductImageCommand value => value with { },
            ReorderProductImagesCommand value => value with { },
            SetProductThumbnailCommand value => value with { },
            _ => throw new ArgumentException("Unknown catalog command.", nameof(command))
        };
        var ids = (command as ReorderProductImagesCommand)?.OrderedImageIds;
        var entries = ids?.ToArray();
        CheckSynchronous(validator, command, expected);
        CheckInput();
        CheckResult(await validator.ValidateAsync(command, TestContext.Current.CancellationToken).ConfigureAwait(true), expected);
        CheckInput();

        void CheckInput()
        {
            Assert.Equal(original, command);
            if (command is ReorderProductImagesCommand order)
            {
                Assert.Same(ids, order.OrderedImageIds);
                if (entries != null)
                {
                    Assert.Equal(entries, order.OrderedImageIds);
                }
            }
        }
    }

    private static void CheckSynchronous<T>(AbstractValidator<T> validator, T command, Failure[] expected)
        => CheckResult(validator.Validate(command), expected);

    private sealed record Failure(string Field, object? Value, string Code, int? Limit = null);

    private static Failure Required(string field, object? value) => new(field, value, "NotEmptyValidator");
    private static Failure Length(string field, string value, int limit) => new(field, value, "MaximumLengthValidator", limit);

    private static void CheckResult(ValidationResult result, Failure[] expected)
    {
        Assert.Equal(expected.Length == 0, result.IsValid);
        CheckFailures(result.Errors, expected);
    }

    private static void CheckFailures(IReadOnlyList<ValidationFailure> actual, Failure[] expected)
    {
        Assert.Equal(expected.Length, actual.Count);
        for (var i = 0; i < expected.Length; ++i)
        {
            var error = actual[i];
            var spec = expected[i];
            Assert.Equal(spec.Field, error.PropertyName);
            Assert.Equal(spec.Code, error.ErrorCode);
            Assert.Equal(spec.Value, error.AttemptedValue);
            Assert.Equal(Severity.Error, error.Severity);
            Assert.Null(error.CustomState);

            var arguments = new Dictionary<string, object?>
            {
                ["PropertyPath"] = spec.Field,
                ["PropertyValue"] = spec.Value,
                ["PropertyName"] = spec.Field switch
                {
                    "ProductId" => "Product Id",
                    "ImageId" => "Image Id",
                    "OrderedImageIds" => "Ordered Image Ids",
                    _ => spec.Field
                }
            };
            if (spec.Limit.HasValue)
            {
                arguments["MinLength"] = 0;
                arguments["MaxLength"] = spec.Limit.Value;
                arguments["TotalLength"] = Assert.IsType<string>(spec.Value).Length;
            }

            var native = ValidatorOptions.Global;
            var formatter = native.MessageFormatterFactory();
            Assert.Equal(arguments.Keys.Order(), error.FormattedMessagePlaceholderValues.Keys.Order());
            foreach (var (key, value) in arguments)
            {
                Assert.Equal(value, error.FormattedMessagePlaceholderValues[key]);
                formatter.AppendArgument(key, value!);
            }
            var template = native.LanguageManager.GetString(spec.Code, CultureInfo.CurrentUICulture);
            Assert.Equal(formatter.BuildMessage(template), error.ErrorMessage);
        }
    }
}
