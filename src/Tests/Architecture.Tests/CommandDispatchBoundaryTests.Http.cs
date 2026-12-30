using System.Globalization;
using System.Resources;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Web.Localization;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Billing.Contracts.v1.Subscriptions;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ForgotPassword;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Architecture.Tests;

public sealed partial class CommandDispatchBoundaryTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("ar-OM")]
    public async Task HttpValidationProblemsKeepOrderedMessagesAndExcludeAttemptedValues(string language)
    {
        var builder = PlatformBuilder();
        builder.AddModules(ModuleAssemblyDiscovery.GetModuleAssemblies());
        await using var app = builder.Build();

        var blank = new string(' ', 65);
        await CheckProblem<AssignSubscriptionCommand, Guid>(app.Services, language, new(blank, blank), blank,
            ("TenantId", "NotEmptyValidator"), ("TenantId", "MaximumLengthValidator"),
            ("PlanKey", "NotEmptyValidator"), ("PlanKey", "MaximumLengthValidator"));

        var marker = Guid.NewGuid().ToString("N");
        await CheckProblem<ForgotPasswordCommand, string>(app.Services, language, new() { Email = marker }, marker,
            ("Email", "EmailValidator"));

        const string whitespace = "\u2003\t\u3000";
        await CheckProblem<DisableTwoFactorCommand, bool>(app.Services, language, new(whitespace), whitespace,
            ("CurrentPassword", "NotEmptyValidator"));
    }

    private static async Task CheckProblem<TCommand, TResponse>(
        IServiceProvider services, string language, TCommand command, string attempted,
        params (string Field, string Code)[] expected)
        where TCommand : class, ICommand<TResponse>
    {
        // Run the registered middleware around the mediator stage in production order.
        // Only the terminal delegate is a probe. No route binding, account access or network is needed.
        var middleware = new ApplicationBuilder(services);
        middleware.UseExceptionHandler();
        middleware.UseGhaylLocalization();
        var diagnostic = Guid.NewGuid().ToString("N");
        ValidationFailure[] failures = [];
        middleware.Run(async request =>
        {
            var stage = Assert.Single(request.RequestServices.GetServices<IPipelineBehavior<TCommand, TResponse>>());
            try
            {
                await stage.Handle(command, static (_, _) => throw new InvalidOperationException("Unexpected dispatch"),
                    request.RequestAborted);
            }
            catch (ValidationException error)
            {
                failures = error.Errors.ToArray();
                error.Data["diagnostic"] = diagnostic;
                throw;
            }
        });

        await using var scope = services.CreateAsyncScope();
        using var body = new MemoryStream();
        var context = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            RequestAborted = TestContext.Current.CancellationToken
        };
        context.Request.Path = "/api/v1/validation";
        context.Request.Headers.AcceptLanguage = language;
        context.Response.Body = body;
        await middleware.Build()(context);

        Assert.Equal(expected, failures.Select(failure => (failure.PropertyName, failure.ErrorCode)));
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Equal(language, context.Response.Headers.ContentLanguage.ToString());
        using var json = JsonDocument.Parse(body.ToArray());
        var problem = json.RootElement;
        AssertRedacted(problem, attempted, diagnostic);
        var properties = problem.EnumerateObject().ToArray();
        string[] publicFields = ["type", "title", "status", "detail", "instance", "errors", "traceId", "correlationId"];
        Assert.Equal(publicFields.Order(StringComparer.Ordinal), properties.Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(StatusCodes.Status400BadRequest, problem.GetProperty("status").GetInt32());
        var resources = new ResourceManager(typeof(SharedResources));
        var culture = CultureInfo.GetCultureInfo(language);
        Assert.Equal(resources.GetString("Error.Validation", culture), problem.GetProperty("title").GetString());
        Assert.Equal(resources.GetString("Error.Validation.Detail", culture), problem.GetProperty("detail").GetString());

        var errors = problem.GetProperty("errors");
        var groups = failures.GroupBy(failure => failure.PropertyName, StringComparer.Ordinal).ToArray();
        Assert.Equal(groups.Select(group => group.Key), errors.EnumerateObject().Select(field => field.Name));
        foreach (var group in groups)
        {
            var messages = errors.GetProperty(group.Key).EnumerateArray().Select(item => item.GetString());
            Assert.Equal(group.Select(failure => failure.ErrorMessage), messages);
        }
    }

    private static void AssertRedacted(JsonElement element, string attempted, string diagnostic)
    {
        // Inspect decoded strings before any assertion could print a leaked value.
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                CheckText(property.Name);
                AssertRedacted(property.Value, attempted, diagnostic);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                AssertRedacted(item, attempted, diagnostic);
            }
        }
        else if (element.ValueKind == JsonValueKind.String)
        {
            CheckText(element.GetString()!);
        }

        void CheckText(string text)
        {
            bool leaked = text.Contains(attempted, StringComparison.Ordinal) ||
                text.Contains(diagnostic, StringComparison.Ordinal) ||
                text.Contains(nameof(ValidationException), StringComparison.Ordinal);
            Assert.False(leaked, "A validation response exposed an attempted value or internal diagnostic.");
        }
    }
}
