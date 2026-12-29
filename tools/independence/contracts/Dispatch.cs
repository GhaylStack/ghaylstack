using System.Diagnostics;
using FluentValidation;
using GhaylStack.Framework.Web.Mediator;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;
using Mediator;
using Microsoft.Extensions.DependencyInjection;

namespace Ghayl.ContractProbe;

internal sealed partial class Checks
{
    private sealed record Read(int Count) : IQuery<int>;
    private sealed record Write(string Value) : ICommand<int>;

    private async Task DispatchAsync()
    {
        Case("09.registration", () =>
        {
            var services = new ServiceCollection();
            Check(ReferenceEquals(services, services.EnableMediator()), "fluent registration");
            using var provider = services.BuildServiceProvider();
            var stage = provider.GetRequiredService<IPipelineBehavior<Read, int>>();
            Check(stage is ValidationBehavior<Read, int> &&
                !ReferenceEquals(stage, provider.GetRequiredService<IPipelineBehavior<Read, int>>()),
                "transient stage per resolution");
            Throws<ArgumentNullException>(() => ((IServiceCollection)null!).EnableMediator());
        });
        await CaseAsync("09.pass-through", async () =>
        {
            var input = new Read(7);
            using var cancellation = new CancellationTokenSource();
            var calls = 0;
            var pipeline = new ValidationBehavior<Read, int>([]);
            var output = await pipeline.Handle(input, (actual, token) =>
            {
                calls++;
                Check(ReferenceEquals(input, actual) && token == cancellation.Token, "request and token identity");
                return new ValueTask<int>(actual.Count);
            }, cancellation.Token);
            Check(output == input.Count && calls == 1, "single call");
            await ThrowsAsync<ArgumentNullException>(() => pipeline.Handle(input, null!, cancellation.Token).AsTask());
            var failure = new InvalidOperationException();
            Check(ReferenceEquals(failure, await ThrowsAsync<InvalidOperationException>(() =>
                pipeline.Handle(input, (_, _) => ValueTask.FromException<int>(failure), default).AsTask())),
                "downstream failure identity");
        });
        await CaseAsync("09.async-validation", async () =>
        {
            using var cancellation = new CancellationTokenSource();
            var validator = new InlineValidator<Write>();
            var visits = 0;
            validator.RuleFor(command => command.Value).MustAsync(async (value, token) =>
            {
                await Task.Yield();
                visits++;
                Check(token == cancellation.Token, "validator token");
                return value.Length > 0;
            }).WithErrorCode("empty");
            var enumerations = 0;
            IEnumerable<IValidator<Write>> OnePass()
            {
                Check(++enumerations == 1, "validator enumeration repeated");
                yield return validator;
            }
            var validation = new ValidationBehavior<Write, int>(OnePass());
            var calls = 0;
            ValueTask<int> Handler(Write command, CancellationToken _) => new(++calls);
            var rejected = await ThrowsAsync<ValidationException>(() =>
                validation.Handle(new Write(""), Handler, cancellation.Token).AsTask());
            Check(calls == 0 && rejected.Errors.Single() is { PropertyName: "Value", ErrorCode: "empty" },
                "invalid command must not dispatch");
            Check(await validation.Handle(new Write("ok"), Handler, cancellation.Token) == 1 && visits == 2,
                "valid command executes after reuse");
        });
        await CaseAsync("09.validation-cancellation", async () =>
        {
            using var cancellation = new CancellationTokenSource();
            var validator = new InlineValidator<Read>();
            validator.RuleFor(r => r.Count).MustAsync(async (_, token) =>
            {
                await cancellation.CancelAsync();
                token.ThrowIfCancellationRequested();
                return true;
            });
            var pipeline = new ValidationBehavior<Read, int>([validator]);
            var problem = await ThrowsAsync<OperationCanceledException>(() =>
                pipeline.Handle(new Read(1), (_, _) => throw new ProbeFailure("dispatch after cancellation"),
                    cancellation.Token).AsTask());
            Check(problem.CancellationToken == cancellation.Token, "cancellation identity");
        });
        await CaseAsync("09.independent-validation-errors", async () =>
        {
            var first = new InlineValidator<Read>();
            var second = new InlineValidator<Read>();
            first.RuleFor(read => read.Count).GreaterThan(9).WithErrorCode("minimum");
            second.RuleFor(read => read.Count).LessThan(-1).WithErrorCode("maximum");
            var validation = new ValidationBehavior<Read, int>([first, second]);
            var rejected = await ThrowsAsync<ValidationException>(() => validation.Handle(new Read(0),
                (_, _) => throw new ProbeFailure("invalid query dispatched"), default).AsTask());
            var codes = rejected.Errors.Select(failure => failure.ErrorCode).ToArray();
            Check(codes.SequenceEqual(["minimum", "maximum"]),
                $"expected two ordered failures, got {codes.Length}");
        });
        await CaseAsync("09.tracing", async () =>
        {
            using var source = new ActivitySource("Ghayl.ContractProbe");
            var behavior = new MediatorTracingBehavior<Read, int>(source);
            var request = new Read(4);
            var result = await behavior.Handle(request, (item, _) => new(item.Count), default);
            Check(result == 4, "no-listener result");
            var completed = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = candidate => ReferenceEquals(candidate, source),
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStopped = completed.Add
            };
            ActivitySource.AddActivityListener(listener);
            await behavior.Handle(request, (item, _) => new(item.Count), default);
            var cause = new ArithmeticException("contract check");
            var captured = await ThrowsAsync<ArithmeticException>(() => behavior.Handle(request,
                (_, _) => throw cause, default).AsTask());
            Check(ReferenceEquals(captured, cause), "trace preserves exception identity");
            Check(completed.Count == 2 && completed[0].Kind == ActivityKind.Internal
                && completed[0].OperationName == "Mediator Read"
                && Equals(completed[0].GetTagItem("mediator.request_type"), typeof(Read).FullName)
                && completed[0].Status == ActivityStatusCode.Ok
                && completed[1].Status == ActivityStatusCode.Error
                && Equals(completed[1].GetTagItem("exception.type"), typeof(ArithmeticException).FullName),
                "balanced internal spans with success and failure status");
            await ThrowsAsync<ArgumentNullException>(() =>
                behavior.Handle(null!, (_, _) => new(0), default).AsTask());
            await ThrowsAsync<ArgumentNullException>(() => behavior.Handle(request, null!, default).AsTask());
        });
    }
}
