# Source-owned distribution and publication

Maintain two distinct concepts:
1. Repository / GitHub Template: source checkout or GitHub's Use this template; it does not rename every project or generate per-app secrets.
2. NuGet-hosted GhaylStack.NET.StarterKit and the GhaylStack.CLI command g: installable source template and wrapper that generate a renamed project.

Only the source template and CLI are publishing products. Do not package domain modules as opaque runtime NuGet dependencies. Generated applications own their source.

Before a distribution change:
- Read .template.config/template.json, templates/GhaylStack.NET.StarterKit.csproj, templates/manifest.py and templates/content-files.txt; check CLI g new behavior.
- Template package content is explicitly allowlisted from Git tracked files. After adding or deleting tracked sources, regenerate or check the manifest intentionally. Do not use a broad glob that includes secrets or build outputs.
- Validate new template symbols in all source variants (Aspire, frontend and optional mobile). Ensure exclusion paths do not break generated solution references or license notices.
- Keep LICENSE, NOTICE, THIRD-PARTY-NOTICES.md and licenses/ intact. Audit every bundled asset and library's redistribution requirements.
- v1.0.2 is already released; do not overwrite its immutable NuGet assets or tag. New template content requires a new release version and release gates.
- Production Docker/GHCR image publication, repo visibility, NuGet publish and site publication require explicit authorization; no accidental auto-push.
- Site docs live in GhaylStack/GhaylStack.github.io and are deployed separately. Report work in that repo only after it is actually committed/verified.

For maintainers (only when the paths exist):

    python templates/manifest.py --check
    dotnet pack templates/GhaylStack.NET.StarterKit.csproj -c Release
    dotnet build src/GhaylStack.slnx -c Release -warnaserror

Before release: inspect CI, source archive smoke, package SHA-256 checks, Windows consumer acceptance and private security process. Do not claim package publication from a successful local pack.
