using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GhaylStack.CLI.Infrastructure;

namespace GhaylStack.CLI.Creation;

internal static class DevelopmentFiles
{
    private const string GitRules = ".gitignore";
    private const string DockerRules = ".dockerignore";
    private const string Symbols = "!_-";

    internal static async Task<bool> PrepareAsync(string root, string name, CancellationToken cancellationToken)
    {
        string api = $"src/Host/{name}.Api/{GhaylConstants.LocalSettings}";
        string example = GhaylConstants.DotEnv + ".example";
        string localFile = CheckedPath(root, api);
        string sample = CheckedPath(root, example);
        string dockerFile = CheckedPath(root, GhaylConstants.DotEnv);
        bool makeDocker = File.Exists(sample) && !File.Exists(dockerFile);

        // No key material is created until every required exclusion is present.
        RequireExclusion(root, GitRules, api);
        RequireExclusion(root, DockerRules, api);
        if (makeDocker)
        {
            RequireExclusion(root, GitRules, GhaylConstants.DotEnv);
        }

        if (!File.Exists(localFile))
        {
            using var output = CreatePrivate(localFile);
            var settings = new
            {
                JwtOptions = new { SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)) },
            };
            await JsonSerializer.SerializeAsync(output, settings, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        if (makeDocker)
        {
            string source = await File.ReadAllTextAsync(sample, cancellationToken).ConfigureAwait(false);
            using var output = CreatePrivate(dockerFile);
            byte[] content = Encoding.UTF8.GetBytes(Customize(source));
            await output.WriteAsync(content, cancellationToken).ConfigureAwait(false);
        }

        return makeDocker;
    }

    private static FileStream CreatePrivate(string path)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return new FileStream(path, options);
    }

    private static string CheckedPath(string root, string relative)
    {
        string absolute = root;
        foreach (string part in relative.Split('/'))
        {
            absolute = Path.Combine(absolute, part);
            if (new FileInfo(absolute).LinkTarget is not null)
            {
                throw new IOException($"Cannot use a linked path for private settings. Check {relative}.");
            }
        }

        return absolute;
    }

    private static void RequireExclusion(string root, string rules, string target)
    {
        string path = CheckedPath(root, rules);
        string file = Path.GetFileName(target);
        bool excluded = false;
        if (File.Exists(path))
        {
            foreach (string line in File.ReadLines(path))
            {
                string pattern = line.Trim();
                if (pattern.StartsWith('!', StringComparison.Ordinal))
                {
                    string exception = pattern[1..].TrimStart('/');
                    if (FileSystemName.MatchesSimpleExpression(exception, target) ||
                        FileSystemName.MatchesSimpleExpression(exception, file))
                    {
                        excluded = false;
                    }
                }
                else if (pattern == file || pattern == "**/" + file || pattern.TrimStart('/') == target)
                {
                    excluded = true;
                }
            }
        }

        if (!excluded)
        {
            throw new IOException($"Add **/{file} to {rules} before creating private development settings.");
        }
    }

    private static string Customize(string source)
    {
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["JWT_SIGNING_KEY"] = Password(48),
            ["SEED_ADMIN_PASSWORD"] = Password(20),
            ["HANGFIRE_USERNAME"] = "admin",
            ["HANGFIRE_PASSWORD"] = Password(20),
            ["POSTGRES_PASSWORD"] = Password(24),
            ["REDIS_PASSWORD"] = Password(24),
            ["RUSTFS_ACCESS_KEY"] = "rustfsadmin",
            ["RUSTFS_SECRET_KEY"] = Password(24),
            ["GHAYL_API_URL"] = "http://localhost:8080",
            ["GHAYL_ADMIN_URL"] = "http://localhost:8081",
            ["GHAYL_DASHBOARD_URL"] = "http://localhost:8082",
            ["GHAYL_S3_PUBLIC_URL"] = "http://localhost:9000",
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string[] lines = source.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            int split = lines[i].IndexOf('=', StringComparison.Ordinal);
            if (split <= 0)
            {
                continue;
            }

            string key = lines[i][..split].Trim();
            if (replacements.TryGetValue(key, out string? value))
            {
                seen.Add(key);
                string tail = lines[i][(split + 1)..];
                int comment = tail.IndexOf(" #", StringComparison.Ordinal);
                string ending = tail.EndsWith('\r', StringComparison.Ordinal) ? "\r" : string.Empty;
                string suffix = comment >= 0 ? tail[comment..] : ending;
                lines[i] = lines[i][..(split + 1)] + value + suffix;
            }
        }

        string newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var text = new StringBuilder(string.Join('\n', lines));
        foreach (var pair in replacements.Where(pair => !seen.Contains(pair.Key)))
        {
            if (text.Length > 0 && text[^1] != '\n')
            {
                text.Append(newline);
            }

            text.Append(pair.Key).Append('=').Append(pair.Value).Append(newline);
        }

        return text.ToString();
    }

    private static string Password(int length)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789" + Symbols;
        string value;
        do
        {
            value = RandomNumberGenerator.GetString(alphabet, length);
        }
        while (!value.Any(char.IsAsciiLetterUpper) || !value.Any(char.IsAsciiLetterLower) ||
               !value.Any(char.IsAsciiDigit) || !value.Any(Symbols.Contains));

        return value;
    }
}
