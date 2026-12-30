using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace GhaylStack.Framework.Shared.Persistence;

public sealed class DatabaseOptions : IValidatableObject
{
    public string Provider { get; set; } = DbProviders.PostgreSQL;
    public string ConnectionString { get; set; } = string.Empty;
    public string MigrationsAssembly { get; set; } = string.Empty;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrEmpty(ConnectionString))
        {
            var reason = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
                ? "سلسلة الاتصال بقاعدة البيانات مطلوبة."
                : "A database connection string is required.";
            yield return new ValidationResult(reason, [nameof(ConnectionString)]);
        }
    }
}
