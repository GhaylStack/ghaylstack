using System;

namespace GhaylStack.Modules.Auditing.Contracts;

/// <summary>Assigns an audit level using only the outer exception.</summary>
public static class ExceptionSeverityClassifier
{
    public static AuditSeverity Classify(Exception ex)
    {
        if (ex is UnauthorizedAccessException)
        {
            return AuditSeverity.Warning;
        }

        if (ex is OperationCanceledException)
        {
            return AuditSeverity.Information;
        }

        // Direct callers historically receive Error even for a null reference.
        return AuditSeverity.Error;
    }
}
