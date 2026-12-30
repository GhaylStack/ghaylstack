using GhaylStack.Framework.Web.Modules;

namespace GhaylStack.Modules.Identity;

public sealed class IdentityModuleConstants : IModuleConstants
{
    public const string SchemaName = "identity";
    public const int PasswordLength = 10;

    public string ModuleId => "Identity";
    public string ModuleName => ModuleId;
    public string ApiPrefix => "identity";
}
