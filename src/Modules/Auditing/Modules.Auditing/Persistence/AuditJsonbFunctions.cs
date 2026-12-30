namespace GhaylStack.Modules.Auditing.Persistence;

public static class AuditJsonbFunctions
{
    /// <summary>Translation marker for server-side audit payload predicates.</summary>
    public static string AsText(string payloadJson) =>
        throw new InvalidOperationException("Audit payload conversion requires a translated database query.");
}
