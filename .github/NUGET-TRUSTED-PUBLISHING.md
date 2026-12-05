# NuGet.org Trusted Publishing — GhaylStack v1.0.2

## What is already published

The following artifacts are **published on GitHub Releases**, not automatically on NuGet.org:

- [GhaylStack CLI 1.0.2](https://github.com/GhaylStack/ghaylstack/releases/download/v1.0.2/GhaylStack.CLI.1.0.2.nupkg)
- [GhaylStack StarterKit 1.0.2](https://github.com/GhaylStack/ghaylstack/releases/download/v1.0.2/GhaylStack.NET.StarterKit.1.0.2.nupkg)
- [SHA-256 checksums](https://github.com/GhaylStack/ghaylstack/releases/download/v1.0.2/SHA256SUMS.txt)

The existing initial GitHub release workflow reported `NuGet: skipped` because it required two repository variables. This manual, standalone workflow eliminates those variables and **publishes exactly the already-released artifacts**, after verifying SHA-256 and NuGet package metadata. It does not rebuild v1.0.2, create a new tag, or need a long-lived API key.

## One-time NuGet.org authorization

1. Sign in to [nuget.org](https://www.nuget.org) as the **package owner**, and select **Manage Packages**. Confirm the same user or NuGet organization owns both `GhaylStack.CLI` and `GhaylStack.NET.StarterKit`. Signing in is not proof of package ownership.
2. Open [Trusted Publishing](https://www.nuget.org/account/trustedpublishing) and create a **GitHub Actions** policy with these exact fields:
   - Repository Owner: `GhaylStack`
   - Repository: `ghaylstack`
   - Workflow file: **`nuget-publish-v1.0.2.yml`** (file name only; do not type `.github/workflows/`)
   - Environment: `nuget`
   - Policy owner: NuGet account or organization owning both package IDs, normally `abdo92370707` when confirmed
   - Scope: allow publishing new **versions of existing packages**, restricted to `GhaylStack.CLI` and `GhaylStack.NET.StarterKit` (or `GhaylStack.*` when a single glob is required)
3. Configure the GitHub Actions `nuget` environment at [repository environments](https://github.com/GhaylStack/ghaylstack/settings/environments), including any required reviewer permissions.

## Launch the verified publish

Visit [Publish verified v1.0.2 packages to NuGet](https://github.com/GhaylStack/ghaylstack/actions/workflows/nuget-publish-v1.0.2.yml), choose **Run workflow**, and keep the branch at `main`. Enter the actual NuGet package-owner account in `nuget_owner` (default: `abdo92370707`).

The workflow will download the signed-off GitHub release assets, verify their SHA-256 hashes and embedded package IDs, get a short-lived OIDC key using `NuGet/login`, publish both packages, and check that both appear in the public NuGet feed.

**No GitHub repository variables, NuGet API keys or passwords are required for this workflow.**

This publishing workflow must only run after the matching Trusted Publishing policy is configured. If the account signed in to nuget.org is not an owner of either package, add/confirm ownership before attempting to publish.

Official guide: https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing

## بالعربية

بعد التأكد من ملكية الحزمتين في NuGet، افتح **Trusted Publishing** وأنشئ سياسة Github Actions لمستودع `GhaylStack/ghaylstack` وملف `nuget-publish-v1.0.2.yml` وبيئة `nuget`. ثم شغّل مسار النشر اليدوي من GitHub. سيستخدم حزم إصدار GitHub الأصلية بعد فحص بصمتها ولن يخزّن كلمة مرور أو مفتاح API دائمًا.
