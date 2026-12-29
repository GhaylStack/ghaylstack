namespace GhaylStack.Framework.Web.Modules;

/// <summary>Declares a module and its position in the host's startup sequence.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class GhaylModuleAttribute(Type moduleType, int order = 0) : Attribute
{
    public Type ModuleType { get; } = moduleType ?? throw new ArgumentNullException(nameof(moduleType));

    public int Order { get; } = order;
}
