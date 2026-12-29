namespace GhaylStack.Modules.Identity.Services;

public static class DeviceTypeClassifier
{
    public static string Classify(string? deviceFamily)
    {
        var label = deviceFamily?.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(label))
        {
            return "Desktop";
        }

        if (label.Contains("mobile", StringComparison.Ordinal) ||
            label.Contains("phone", StringComparison.Ordinal) ||
            label.Contains("android", StringComparison.Ordinal))
        {
            return "Mobile";
        }

        return label.Contains("tablet", StringComparison.Ordinal) || label.Contains("ipad", StringComparison.Ordinal)
            ? "Tablet"
            : "Desktop";
    }
}
