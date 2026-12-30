using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace GhaylStack.DbMigrator;

internal sealed record MigratorCommand(string Command, string? Tenant, bool CatalogOnly, bool SeedAfter, bool Help)
{
    public const string HelpText = """
        GhaylStack.DbMigrator [apply | seed | list-pending] [--tenant ID | --catalog-only] [--seed]
        GhaylStack.DbMigrator seed-demo
        GhaylStack.DbMigrator -h | --help

        apply          Migrate the catalog and selected tenants. This is the default.
        seed           Prepare the catalog and seed selected tenants without tenant migrations.
        list-pending   Show pending catalog migrations without writing to the database.
        seed-demo      Populate an isolated Development installation with sample data.
        --tenant ID    Select one tenant. --tenant=ID is also accepted. Omit for all tenants.
        --catalog-only Skip tenant work.
        --seed         Seed each tenant immediately after applying its migrations.
        -h, --help     Show this help without opening a database.
        Exit codes     0 success, 1 invalid input, cancellation or failure.
        """;

    internal const string ArabicHelp = """
        GhaylStack.DbMigrator [apply | seed | list-pending] [--tenant ID | --catalog-only] [--seed]
        GhaylStack.DbMigrator seed-demo
        GhaylStack.DbMigrator -h | --help

        apply          ترحيل السجل والمستأجرين المحددين، وهو الأمر الافتراضي.
        seed           تجهيز السجل وتهيئة بيانات المستأجرين دون ترحيل قواعدهم.
        list-pending   عرض ترحيلات السجل المعلقة دون كتابة بيانات.
        seed-demo      إضافة بيانات تجريبية في بيئة تطوير معزولة.
        --tenant ID    تحديد مستأجر واحد، ويُقبل أيضاً --tenant=ID. عند إغفاله يُختار الجميع.
        --catalog-only العمل على السجل فقط.
        --seed         تهيئة بيانات كل مستأجر بعد ترحيله مباشرة.
        -h, --help     عرض المساعدة دون فتح اتصال.
        رموز الخروج    0 للنجاح و1 لخطأ في الإدخال أو الإلغاء أو الفشل.
        """;

    public static MigratorCommand Parse(string[] args) => Read(args).Command;

    internal static (MigratorCommand Command, Dictionary<string, string?> Overrides) Read(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (args.Any(arg => IsOption(arg, "-h") || IsOption(arg, "--help")))
        {
            return (new("apply", null, false, false, true), settings);
        }

        string? verb = null;
        string? tenant = null;
        bool catalog = false;
        bool seed = false;
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (string.IsNullOrWhiteSpace(argument))
            {
                throw InvalidInput();
            }

            int split = argument.IndexOf('=', StringComparison.Ordinal);
            string key = split < 0 ? argument : argument[..split];
            if (IsOption(key, "--tenant"))
            {
                string id = Value(args, ref index, split);
                if (tenant is not null || !ValidIdentifier(id))
                {
                    throw InvalidInput();
                }

                tenant = id;
            }
            else if (IsOption(argument, "--catalog-only") && !catalog)
            {
                catalog = true;
            }
            else if (IsOption(argument, "--seed") && !seed)
            {
                seed = true;
            }
            else if (Canonical(argument) is { } command && verb is null)
            {
                verb = command;
            }
            else
            {
                // Configuration values and tenant identifiers never participate in verb detection.
                string path = key.StartsWith("--", StringComparison.Ordinal) ? key[2..] : key;
                if (!IsSetting(path) || !settings.TryAdd(path, Value(args, ref index, split)))
                {
                    throw InvalidInput();
                }
            }
        }

        verb ??= "apply";
        if ((catalog && tenant is not null) ||
            (seed && (catalog || verb != "apply")) ||
            (verb == "seed-demo" && (tenant is not null || catalog)) ||
            (verb == "seed" && catalog))
        {
            throw InvalidInput();
        }

        return (new(verb, tenant, catalog, seed, false), settings);
    }

    private static bool IsSetting(string key)
    {
        string[] parts = key.Split(':');
        return parts.Length > 1 &&
            parts[0].ToUpperInvariant() is "DATABASEOPTIONS" or "SEED" or "BILLING" or "CACHINGOPTIONS" or "JWTOPTIONS" &&
            parts.All(part => part.Length > 0 && part.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'));
    }

    private static string Value(string[] args, ref int index, int split)
    {
        if (split >= 0)
        {
            return args[index][(split + 1)..];
        }

        if (++index >= args.Length || string.IsNullOrWhiteSpace(args[index]) || args[index][0] == '-' || Canonical(args[index]) is not null)
        {
            throw InvalidInput();
        }

        return args[index];
    }

    private static bool ValidIdentifier(string value) =>
        value.Length > 0 && char.IsLetterOrDigit(value[0]) &&
        value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.');

    private static string? Canonical(string value) => value.ToUpperInvariant() switch
    {
        "APPLY" => "apply",
        "SEED" => "seed",
        "LIST-PENDING" => "list-pending",
        "SEED-DEMO" => "seed-demo",
        _ => null
    };

    private static bool IsOption(string? value, string option) =>
        string.Equals(value, option, StringComparison.OrdinalIgnoreCase);

    private static ArgumentException InvalidInput() => new(MigratorText.Select(
        "Invalid migrator command or conflicting options. See --help.",
        "أمر الترحيل غير صالح أو الخيارات متعارضة. راجع --help."));
}

internal static class MigratorText
{
    private static readonly Action<ILogger, string, Exception?> Write =
        LoggerMessage.Define<string>(LogLevel.Information, new EventId(1, "Migration"), "{Status}");

    internal static void Report(ILogger logger, string english, string arabic) =>
        Write(logger, Select(english, arabic), null);

    internal static string Select(string english, string arabic) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? arabic : english;
}
