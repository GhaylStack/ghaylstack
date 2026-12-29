using System.Runtime.ExceptionServices;

namespace GhaylStack.Framework.Eventing;

internal sealed class DeliveryErrors
{
    private List<Exception>? _failures;

    internal void Record(Exception failure) => (_failures ??= []).Add(failure);

    internal void ThrowIfAny()
    {
        if (_failures is [var single])
        {
            ExceptionDispatchInfo.Throw(single);
        }

        if (_failures is not null)
        {
            throw new AggregateException(_failures);
        }
    }
}
