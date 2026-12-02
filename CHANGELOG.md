# Changelog

## Unreleased

* Resolve webhook details across validated pages, including subscriptions beyond the first page.
* Generate invoice PDFs with the sandboxed Chromium engine used by reporting.
* Display the Omani rial with the ISO code OMR.

* Updated the development RedisInsight sidecar to 3.10.2 after scanning the pinned images.
- Pin the tested PostgreSQL and pgAdmin maintenance images in AppHost to reduce known vulnerabilities.
* Reuse sandboxed Chromium across independent print contexts, fix Arabic notification action sizing on Android, make RedisInsight opt-in, and rebuild the PostgreSQL privilege helper with a patched toolchain.
- Pin the reviewed PostgreSQL 18.7 Alpine preview image, separate its data volume, and require explicit local opt-in for administration tools. Document migration and the time-limited Expo build-tool assessment.
