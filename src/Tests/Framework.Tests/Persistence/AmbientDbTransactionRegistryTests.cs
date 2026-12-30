using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Shouldly;
using Xunit;

namespace Framework.Tests.Persistence;

public class AmbientDbTransactionRegistryTests
{
    private static readonly HashSet<string> Hooks = new(StringComparer.Ordinal)
    {
        nameof(IDbTransactionInterceptor.TransactionStarted),
        nameof(IDbTransactionInterceptor.TransactionStartedAsync),
        nameof(IDbTransactionInterceptor.TransactionUsed),
        nameof(IDbTransactionInterceptor.TransactionUsedAsync),
        nameof(IDbTransactionInterceptor.TransactionCommitted),
        nameof(IDbTransactionInterceptor.TransactionCommittedAsync),
        nameof(IDbTransactionInterceptor.TransactionRolledBack),
        nameof(IDbTransactionInterceptor.TransactionRolledBackAsync),
        nameof(IDbTransactionInterceptor.TransactionFailed),
        nameof(IDbTransactionInterceptor.TransactionFailedAsync)
    };

    [Fact]
    public void Registry_Should_Actually_Implement_Every_Interceptor_Hook_It_Relies_On()
    {
        var registry = typeof(AmbientDbTransactionRegistry);
        var map = registry.GetInterfaceMap(typeof(IDbTransactionInterceptor));
        var inherited = map.InterfaceMethods.Zip(map.TargetMethods)
            .Where(slot => Hooks.Contains(slot.First.Name) && slot.Second.DeclaringType != registry)
            .Select(slot => slot.First.Name)
            .ToArray();

        inherited.ShouldBeEmpty($"Hooks missing from {registry.Name}: {string.Join(", ", inherited)}");
    }
}
