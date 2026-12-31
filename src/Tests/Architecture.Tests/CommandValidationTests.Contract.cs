using System.Reflection;
using FluentValidation;
using FluentValidation.Validators;
using GhaylStack.Modules.Multitenancy.Contracts.v1.ChangeTenantActivation;
using Xunit;

namespace Architecture.Tests;

public sealed partial class CommandValidationTests
{
    private const string Required = "NotEmptyValidator";
    private const string Present = "NotNullValidator";
    private const string Maximum = "MaximumLengthValidator";

    private sealed record Failure(Field Field, string Code);

    private sealed record Field(string Name, string Label, string First = Required, string? Second = null, int Limit = 0)
    {
        public Failure Missing => new(this, First);
        public Failure Invalid => new(this, Second!);
        public IEnumerable<string> Components => Second is null ? [First] : [First, Second];
    }

    private static Field Limited(string name, string label, int limit) => new(name, label, Required, Maximum, limit);

    // Each row supplies one failing request that exercises every group, in expected failure order.
    private static async Task Contract<T>(AbstractValidator<T> validator, T invalid, T valid, params Failure[] expected)
        where T : class
    {
        Field[] fields = expected.Select(f => f.Field).Distinct().ToArray();
        CheckType(validator);
        CheckDescriptor(validator, fields);
        await CheckSelection(validator, invalid, fields, expected).ConfigureAwait(true);
        await CheckCultures(validator, invalid, expected).ConfigureAwait(true);
        await CheckCascade(validator, invalid, expected).ConfigureAwait(true);

        var token = TestContext.Current.CancellationToken;
        Assert.Throws<InvalidOperationException>(() => validator.Validate((T)null!));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync((T)null!, token)).ConfigureAwait(true);
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancelled.CancelAsync().ConfigureAwait(true);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(invalid, cancelled.Token)).ConfigureAwait(true);
        Assert.Equal(cancelled.Token, error.CancellationToken);
        await Check(validator, valid).ConfigureAwait(true);
        await Check(validator, invalid, expected).ConfigureAwait(true);
    }

    private static void CheckType<T>(AbstractValidator<T> validator)
    {
        var type = validator.GetType();
        Assert.True(type.IsSealed);
        Assert.Equal(typeof(T) != typeof(ChangeTenantActivationCommand), type.IsPublic);
        Assert.Equal(typeof(T).Name + "Validator", type.Name);
        Assert.Equal(type.Assembly.GetName().Name + ".Contracts", typeof(T).Assembly.GetName().Name);
        Assert.Equal(typeof(AbstractValidator<T>), type.BaseType);
        Assert.Contains(typeof(IValidator<T>), type.GetInterfaces());
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var constructor = Assert.IsAssignableFrom<ConstructorInfo>(Assert.Single(type.GetMembers(flags)));
        Assert.Empty(constructor.GetParameters());
        Assert.Equal(CascadeMode.Continue, validator.ClassLevelCascadeMode);
        Assert.Equal(CascadeMode.Continue, validator.RuleLevelCascadeMode);
    }

    private static void CheckDescriptor<T>(AbstractValidator<T> validator, Field[] fields)
    {
        var descriptor = validator.CreateDescriptor();
        var rules = descriptor.Rules.ToArray();
        var members = descriptor.GetMembersWithValidators();
        Assert.Equal(fields.Select(f => f.Name), rules.Select(r => r.PropertyName));
        Assert.Equal(fields.Select(f => f.Name), members.Select(m => m.Key));
        foreach (var (field, rule) in fields.Zip(rules))
        {
            var property = typeof(T).GetProperty(field.Name)!;
            Assert.Equal(property, rule.Member);
            Assert.Equal(property.PropertyType, rule.TypeToValidate);
            Assert.Equal(field.Label, descriptor.GetName(field.Name));
            Assert.Same(rule, Assert.Single(descriptor.GetRulesForMember(field.Name)));
            Assert.Equal(field.Components, members[field.Name].Select(c => c.Validator.Name));
            Assert.Equal(field.Components, descriptor.GetValidatorsForMember(field.Name).Select(c => c.Validator.Name));
            Assert.Equal(field.Components, rule.Components.Select(c => c.Validator.Name));
            Assert.False(rule.HasCondition || rule.HasAsyncCondition);
            Assert.Empty(rule.RuleSets ?? []);
            Assert.Empty(rule.DependentRules ?? []);
            Assert.All(rule.Components, component => Assert.False(component.HasCondition || component.HasAsyncCondition));
            if (field.Limit > 0)
            {
                var length = Assert.IsAssignableFrom<ILengthValidator>(rule.Components.Last().Validator);
                Assert.Equal(0, length.Min);
                Assert.Equal(field.Limit, length.Max);
            }
        }
    }

    private static async Task CheckSelection<T>(AbstractValidator<T> validator, T command, Field[] fields, Failure[] expected)
        where T : class
    {
        foreach (var property in typeof(T).GetProperties())
        {
            Failure[] selected = expected.Where(e => e.Field.Name == property.Name).ToArray();
            await CheckSelected(validator, command, [property.Name], selected).ConfigureAwait(true);
        }
        string[] reverse = fields.Reverse().Select(f => f.Name).ToArray();
        await CheckSelected(validator, command, reverse, expected).ConfigureAwait(true);
    }

    private static async Task CheckSelected<T>(AbstractValidator<T> validator, T command, string[] names, Failure[] expected)
        where T : class
    {
        var token = TestContext.Current.CancellationToken;
        var sync = validator.Validate(command, options => options.IncludeProperties(names));
        var asyncResult = await validator.ValidateAsync(command, options => options.IncludeProperties(names), token)
            .ConfigureAwait(true);
        CheckResult(sync, command, expected);
        CheckResult(asyncResult, command, expected);
    }

    private static async Task CheckCascade<T>(AbstractValidator<T> validator, T invalid, Failure[] expected)
        where T : class
    {
        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        Failure[] firstGroup = expected.Where(f => f.Field == expected[0].Field).ToArray();
        await Check(validator, invalid, firstGroup).ConfigureAwait(true);

        validator.RuleLevelCascadeMode = CascadeMode.Stop;
        await Check(validator, invalid, expected[0]).ConfigureAwait(true);

        validator.ClassLevelCascadeMode = CascadeMode.Continue;
        Failure[] firstPerGroup = expected.DistinctBy(f => f.Field).ToArray();
        await Check(validator, invalid, firstPerGroup).ConfigureAwait(true);

        validator.RuleLevelCascadeMode = CascadeMode.Continue;
        await Check(validator, invalid, expected).ConfigureAwait(true);
    }
}
