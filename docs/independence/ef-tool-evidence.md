# Inspect the Entity Framework command package

The [reader](../../tools/independence/compliance/inspect_ef_tool.py) checks the local tool manifest in one exact Git commit. It requires the reviewed dotnet-ef 11.0.1 package and a matching publisher and repository signature. It neither installs a tool nor loads the archived code. It verifies the archive in a temporary copy before reading the package manifest, entry point, runtime descriptors and file fingerprints.

## Replay

Use a trusted .NET 11 SDK and Python 3.11 or later. Supply a regular local copy of [dotnet-ef 11.0.1](https://www.nuget.org/packages/dotnet-ef/11.0.1) from the NuGet registry, a clean checkout and the full Git commit to inspect. Set the working directory to the repository root. The [SDK signature verifier](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-nuget-verify) can require network access to certificate revocation services. Keep certificate validation enabled.

```bash
python -B -m unittest discover -s tools/independence/compliance -p test_ef_tool.py -v
python -I -B tools/independence/compliance/inspect_ef_tool.py "$PACKAGE" --commit "$COMMIT" > "$EVIDENCE"
```

Require exit zero, parse the result and retain it with the package SHA-256 and the inspection code revision. Missing verification data, malformed output or a nonzero exit leaves this check incomplete. The parser expects English SDK output. Review any change to the package, publisher, countersigner or verifier output before updating pins. The fingerprints are evidence for this package version only.

## Interpretation

The reader reports the declaration in the signed package, including the license acceptance flag. No implicit acceptance follows from inspection. Check the tool's own terms and attribution requirements separately. Its dependency descriptor covers the command entry point. Runtime loading, nested helpers, native launchers and the application graph need separate evidence. The repository's tool-selection setting and each runtime configuration's roll-forward policy have different scopes. Preserve both observations.

Retain the general SBOM's unresolved entries for tool dependencies until independent reviewers can link complete package and binary evidence to the shipped scope. The supplementary report cannot authorize packaging, migration, license changes or release.
