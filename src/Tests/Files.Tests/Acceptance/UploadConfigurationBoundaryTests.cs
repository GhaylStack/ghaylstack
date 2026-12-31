using Files.Tests.Services;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files;
using GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;
using GhaylStack.Modules.Files.Services;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Files.Tests.Acceptance.UploadRequestScope;

namespace Files.Tests.Acceptance;

public sealed class UploadConfigurationBoundaryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\u2003")]
    [InlineData("Document")]
    public async Task MissingRuntimeOptionsRemainAnInfrastructureFaultForEveryCategory(string? category)
    {
        using var fixture = new RelocationFixture();
        await fixture.InitializeAsync();
        using var db = fixture.Open(Tenant);
        var saves = 0;
        db.SavingChanges += (_, _) => saves++;
        var storage = Substitute.For<IStorageService>();
        var quota = Substitute.For<IQuotaService>();
        var caller = Substitute.For<ICurrentUser>();
        caller.IsAuthenticated().Returns(true);
        caller.GetTenant().Returns(Tenant);
        caller.GetUserId().Returns(Actor);
        var missing = new MissingOptions();
        var handler = new RequestUploadUrlCommandHandler(db, storage, new FileAccessPolicyRegistry([]),
            quota, caller, missing);
        var request = Sample with { Category = category! };

        Assert.Equal(0, missing.Reads);
        var operation = handler.Handle(request, Stop).AsTask();
        await Assert.ThrowsAsync<NullReferenceException>(() => operation);

        Assert.Equal(1, missing.Reads);
        Assert.Empty(quota.ReceivedCalls());
        Assert.Empty(storage.ReceivedCalls());
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(0, saves);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t")]
    public async Task MissingCategoryWithUsableOptionsRemainsALocalizedInputError(string? category)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { Category = category! };
        var error = await Assert.ThrowsAsync<CustomException>(() => scope.Handler.Handle(request, Stop).AsTask());
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("Files.UnknownCategory", error.MessageKey);
        Assert.Equal(category, Assert.Single(error.MessageArgs));
        await scope.AssertBeforePolicyAsync();
    }

    private sealed class MissingOptions : IOptions<FilesOptions>
    {
        internal int Reads { get; private set; }

        public FilesOptions Value
        {
            get
            {
                Reads++;
                return null!;
            }
        }
    }
}
