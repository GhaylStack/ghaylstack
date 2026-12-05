# NuGet.org Trusted Publishing — GhaylStack v1.0.2

## Publication verified · 5 December 2026

Both v1.0.2 packages are available via NuGet.org. The GitHub Actions publish and **public feed verification** completed successfully:

- [GhaylStack.CLI 1.0.2 on NuGet.org](https://www.nuget.org/packages/GhaylStack.CLI/1.0.2)
- [GhaylStack.NET.StarterKit 1.0.2 on NuGet.org](https://www.nuget.org/packages/GhaylStack.NET.StarterKit/1.0.2)
- [Successful trusted publish, package metadata verification and public feed check](https://github.com/GhaylStack/ghaylstack/actions/runs/47535901964)
- [Immutable GitHub Release packages and SHA-256 checksums](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2)

**Quick install:**

```powershell
dotnet tool install --global GhaylStack.CLI --version 1.0.2
g new MyCompany
```

## Current authorization and security

The active NuGet.org Trusted Publishing policy is:

| Field | Exact value |
| --- | --- |
| NuGet package owner | `abdo92370707` |
| Publisher | GitHub Actions |
| GitHub organization | `GhaylStack` |
| GitHub repository | `ghaylstack` |
| Workflow file | `nuget-publish-v1.0.2.yml` |
| GitHub environment | `nuget` |
| Package scopes | `GhaylStack.CLI` and `GhaylStack.NET.StarterKit` only |

Publishing uses an exchangeable, short-lived **OIDC credential** (`NuGet/login`), not a permanent NuGet API key or GitHub secret.

## How the release was published

The initial one-shot GitHub release successfully created both `.nupkg` assets on 5 December 2026. Its conditional NuGet job was skipped because the historical workflow expected repository variables. The separate verified-publish workflow was then authorized with the policy above and triggered once; it downloaded the already released assets, checked their SHA-256 hashes and NuGet package metadata, pushed them, and confirmed both versions in the official public feed.

The temporary push trigger was **removed after successful upload**. `.github/workflows/nuget-publish-v1.0.2.yml` is manual-only on `main` now, protecting against accidental duplicate runs.

**For a future release:** create a new versioned release and publishing workflow (or carefully refactor to a generic release process). Verify that NuGet policy scopes, workflow filename, GitHub environment and package owner still match before publishing. Do not repeat a v1.0.2 workflow expecting it to update an already published immutable package version.

Official reference: https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing

## بالعربية

نجح إصدار غَيْل 1.0.2 على GitHub وNuGet.org، وتحقق مسار النشر من ظهور الحزمتين في الفهرس العام. سياسة Trusted Publishing مفعّلة للحزمتين فقط، وتستخدم GitHub Actions وبيئة `nuget` دون حفظ مفتاح API دائم. أُزيل مشغّل النشر المؤقت وأصبح المسار يدويًا لتفادي إعادة النشر العرضية.
