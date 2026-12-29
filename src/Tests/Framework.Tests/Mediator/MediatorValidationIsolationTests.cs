using FluentValidation;
using FluentValidation.Results;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using Mediator;
using Xunit;

namespace GhaylStack.Framework.Tests.Mediator;

public sealed class MediatorValidationIsolationTests
{
    private sealed record Submit(string Label, int Quantity) : ICommand<int>;
    private sealed record Lookup(string Key) : IQuery<string>;

    [Fact]
    public async Task NoValidatorsForwardTheSameQueryTokenAndResultOnce()
    {
        var behavior = new ValidationBehavior<Lookup, string>([]);
        var query = new Lookup("sample");
        var token = TestContext.Current.CancellationToken;
        var calls = 0;

        var value = await behavior.Handle(query, (request, received) =>
        {
            calls++;
            Assert.Same(query, request);
            Assert.Equal(token, received);
            return ValueTask.FromResult(request.Key);
        }, token);

        Assert.Same(query.Key, value);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task SingleUseRegistrationIsReadOnceAcrossMultipleAsyncDispatches()
    {
        var command = new Submit("item", 7);
        var token = TestContext.Current.CancellationToken;
        var enumerations = 0;
        var validations = 0;
        var handled = 0;

        IEnumerable<IValidator<Submit>> Registrations()
        {
            Assert.Equal(1, ++enumerations);
            var validator = new InlineValidator<Submit>();
            validator.RuleFor(item => item.Quantity).MustAsync(async (request, count, received) =>
            {
                await Task.Yield();
                Assert.Same(command, request);
                Assert.Equal(token, received);
                validations++;
                return count > 0;
            });
            yield return validator;
        }

        ValueTask<int> Next(Submit request, CancellationToken received)
        {
            handled++;
            Assert.Same(command, request);
            Assert.Equal(token, received);
            return ValueTask.FromResult(request.Quantity);
        }

        var behavior = new ValidationBehavior<Submit, int>(Registrations());
        Assert.Equal(1, enumerations);
        Assert.Equal(7, await behavior.Handle(command, Next, token));
        Assert.Equal(7, await behavior.Handle(command, Next, token));
        Assert.Equal(2, validations);
        Assert.Equal(2, handled);
        Assert.Equal(1, enumerations);
    }

    [Fact]
    public async Task DelayedFirstValidatorProducesOnlyItsOwnFailuresBeforeFasterRules()
    {
        var input = new Submit("", 0);
        var first = new InlineValidator<Submit>();
        var second = new InlineValidator<Submit>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = false;
        var token = TestContext.Current.CancellationToken;

        first.RuleFor(item => item.Label).CustomAsync(async (_, context, received) =>
        {
            Assert.Equal(token, received);
            context.RootContextData.Add("marker", "first");
            await release.Task.WaitAsync(received).ConfigureAwait(true);
            context.AddFailure(new ValidationFailure(nameof(Submit.Label), "Missing label") { ErrorCode = "required" });
        });
        second.RuleFor(item => item.Quantity).Custom((_, context) =>
        {
            secondStarted = true;
            Assert.Empty(context.RootContextData);
            context.AddFailure(new ValidationFailure(nameof(Submit.Quantity), "Zero quantity") { ErrorCode = "zero" });
        });
        second.RuleFor(item => item.Quantity).GreaterThan(2).WithErrorCode("minimum").WithMessage("Too small");
        var behavior = new ValidationBehavior<Submit, int>([first, second]);

        var pending = behavior.Handle(input, RejectDispatch, token).AsTask();
        Assert.False(secondStarted);
        release.SetResult();
        var rejected = await Assert.ThrowsAsync<ValidationException>(() => pending);
        Assert.True(secondStarted);
        Assert.Equal(new Submit("", 0), input);
        Assert.Collection(rejected.Errors,
            failure => Assert.Equal(("Label", "required", "Missing label"),
                (failure.PropertyName, failure.ErrorCode, failure.ErrorMessage)),
            failure => Assert.Equal(("Quantity", "zero", "Zero quantity"),
                (failure.PropertyName, failure.ErrorCode, failure.ErrorMessage)),
            failure => Assert.Equal(("Quantity", "minimum", "Too small"),
                (failure.PropertyName, failure.ErrorCode, failure.ErrorMessage)));
    }

    [Fact]
    public async Task TwoIndependentRuleResultsReadyInReverseOrderProduceExactlyTwoFailures()
    {
        var labelReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var quantityReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var label = new InlineValidator<Submit>();
        var quantity = new InlineValidator<Submit>();
        label.RuleFor(item => item.Label)
            .MustAsync((_, token) => labelReady.Task.WaitAsync(token)).WithErrorCode("label");
        quantity.RuleFor(item => item.Quantity)
            .MustAsync((_, token) => quantityReady.Task.WaitAsync(token)).WithErrorCode("quantity");
        var behavior = new ValidationBehavior<Submit, int>([label, quantity]);
        var pending = behavior.Handle(new Submit("", 0), RejectDispatch, TestContext.Current.CancellationToken).AsTask();

        quantityReady.SetResult(false);
        labelReady.SetResult(false);
        var rejected = await Assert.ThrowsAsync<ValidationException>(() => pending);

        Assert.Collection(rejected.Errors,
            first => Assert.Equal((nameof(Submit.Label), "label"), (first.PropertyName, first.ErrorCode)),
            second => Assert.Equal((nameof(Submit.Quantity), "quantity"), (second.PropertyName, second.ErrorCode)));
    }

    [Fact]
    public async Task RepeatedRegistrationsEachContributeExactlyOneIndependentFailure()
    {
        var validator = InvalidQuantity();
        var behavior = new ValidationBehavior<Submit, int>([validator, validator]);
        var rejected = await Assert.ThrowsAsync<ValidationException>(() =>
            behavior.Handle(new Submit("item", -1), RejectDispatch, TestContext.Current.CancellationToken).AsTask());

        var failures = rejected.Errors.ToArray();
        Assert.Collection(failures,
            first => Assert.Equal("quantity", first.ErrorCode),
            second => Assert.Equal("quantity", second.ErrorCode));
        Assert.NotSame(failures[0], failures[1]);
    }

    [Fact]
    public async Task SingleInvalidValidatorNeverReachesTheHandler()
    {
        var behavior = new ValidationBehavior<Submit, int>([InvalidQuantity()]);
        var rejected = await Assert.ThrowsAsync<ValidationException>(() =>
            behavior.Handle(new Submit("item", 0), RejectDispatch, TestContext.Current.CancellationToken).AsTask());

        var error = Assert.Single(rejected.Errors);
        Assert.Equal(nameof(Submit.Quantity), error.PropertyName);
        Assert.Equal("quantity", error.ErrorCode);
        Assert.Equal("Out of range", error.ErrorMessage);
    }

    [Fact]
    public async Task NullNextIsRejectedBeforeRulesRun()
    {
        var behavior = new ValidationBehavior<Submit, int>([InvalidQuantity()]);
        await Assert.ThrowsAsync<ArgumentNullException>("next", () =>
            behavior.Handle(new Submit("item", -1), null!, TestContext.Current.CancellationToken).AsTask());
    }

    [Fact]
    public async Task EarlyCancellationStopsTheFirstValidator()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var validator = new InlineValidator<Submit>();
        validator.RuleFor(item => item.Quantity).Custom((_, _) => Assert.Fail("Unexpected validation"));
        var behavior = new ValidationBehavior<Submit, int>([validator]);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            behavior.Handle(new Submit("item", 1), RejectDispatch, cancellation.Token).AsTask());

        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    [Fact]
    public async Task CancellationDuringAnAsyncRuleStopsTheRemainderOfThePipeline()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var trigger = new InlineValidator<Submit>();
        var later = new InlineValidator<Submit>();
        trigger.RuleFor(item => item.Label).CustomAsync(async (_, _, token) =>
        {
            Assert.Equal(cancellation.Token, token);
            await cancellation.CancelAsync().ConfigureAwait(true);
        });
        later.RuleFor(item => item.Quantity).Custom((_, _) => Assert.Fail("Unexpected second validator"));
        var behavior = new ValidationBehavior<Submit, int>([trigger, later]);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            behavior.Handle(new Submit("item", 1), RejectDispatch, cancellation.Token).AsTask());

        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    [Fact]
    public async Task AsyncRuleFailurePreservesTheOriginalException()
    {
        var cause = new InvalidOperationException();
        var validator = new InlineValidator<Submit>();
        validator.RuleFor(item => item.Quantity).CustomAsync((_, _, _) => Task.FromException(cause));
        var behavior = new ValidationBehavior<Submit, int>([validator]);
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            behavior.Handle(new Submit("item", 5), RejectDispatch, TestContext.Current.CancellationToken).AsTask());
        Assert.Same(cause, thrown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreservesHandlerFaultWithOrWithoutValidation(bool validate)
    {
        var behavior = new ValidationBehavior<Submit, int>(validate ? [InvalidQuantity()] : []);
        var input = new Submit("item", 1);
        var token = TestContext.Current.CancellationToken;
        var cause = new InvalidOperationException();
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            behavior.Handle(input, (_, _) => ValueTask.FromException<int>(cause), token).AsTask());
        Assert.Same(cause, thrown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreservesHandlerCancellationWithOrWithoutValidation(bool validate)
    {
        var behavior = new ValidationBehavior<Submit, int>(validate ? [InvalidQuantity()] : []);
        var input = new Submit("item", 1);
        var token = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync();
        var stopped = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            behavior.Handle(input, (_, _) => ValueTask.FromCanceled<int>(cancellation.Token), token).AsTask());
        Assert.Equal(cancellation.Token, stopped.CancellationToken);
    }

    [Fact]
    public async Task ConcurrentRequestsNeverShareRuleStateOrFailures()
    {
        var validator = new InlineValidator<Submit>();
        validator.RuleFor(item => item.Quantity).CustomAsync(async (amount, context, _) =>
        {
            context.RootContextData.Add("amount", amount);
            await Task.Yield();
            Assert.Equal(amount, context.RootContextData["amount"]);
            if (amount % 2 == 0)
            {
                context.AddFailure(context.InstanceToValidate.Label);
            }
        });

        var behavior = new ValidationBehavior<Submit, int>([validator, InvalidQuantity()]);
        var token = TestContext.Current.CancellationToken;
        await Task.WhenAll(Enumerable.Range(1, 64).Select(async index =>
        {
            var input = new Submit($"item-{index}", index);
            if (index % 2 == 0)
            {
                var rejected = await Assert.ThrowsAsync<ValidationException>(() =>
                    behavior.Handle(input, RejectDispatch, token).AsTask()).ConfigureAwait(true);
                Assert.Equal(input.Label, Assert.Single(rejected.Errors).ErrorMessage);
            }
            else
            {
                var result = await behavior.Handle(input, (request, _) => ValueTask.FromResult(request.Quantity), token)
                    .ConfigureAwait(true);
                Assert.Equal(index, result);
            }
        }));
    }

    private static InlineValidator<Submit> InvalidQuantity()
    {
        var validator = new InlineValidator<Submit>();
        validator.RuleFor(item => item.Quantity).GreaterThan(0).WithErrorCode("quantity").WithMessage("Out of range");
        return validator;
    }

    private static ValueTask<int> RejectDispatch(Submit message, CancellationToken cancellationToken)
        => throw new InvalidOperationException("An invalid request reached the handler.");
}
