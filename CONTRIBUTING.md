# Contributing to GhaylStack

Start with the [local setup](README.md#run-locally) and [verification commands](DEVELOPMENT.md#checks). Use synthetic data. Keep credentials, customer records and private diagnostics out of issues, commits and screenshots. Follow [private reporting instructions](SECURITY.md) for suspected vulnerabilities.

## Choose a focused change

- **Bug** — Give the affected version, client, steps, expected result and observed result. Include a regression test where practical.
- **Feature** — Describe the person using it, the task and an observable acceptance criterion. Check whether an existing module already handles the workflow.
- **Documentation** — Try the steps from a clean checkout when possible. Keep shared setup instructions aligned in English and Arabic.

## Verify the affected surfaces

| Change | Evidence to include |
| --- | --- |
| API or data | Relevant test results, expected tenant and permission scope, and migration impact |
| Web interface | Affected client, build, lint and relevant Playwright results. Check both English and right-to-left Arabic, including narrow layouts. |
| Mobile | Tests, type checking, lint and the device or simulator exercised. Report Android and iOS separately. |
| Dependencies or distribution | Lockfile changes, licensing impact and any required updates to [notices](THIRD-PARTY-NOTICES.md) |

Keep module boundaries, attribution and tenant isolation intact. In the pull request, distinguish checks that passed, failed or were skipped. Include rollout or rollback notes when existing installations are affected.

## Community and support / المجتمع والدعم

Use the [issue forms](https://github.com/GhaylStack/ghaylstack/issues/new/choose) to report defects, propose features or correct documentation. Ask general questions in [Discussions](https://github.com/GhaylStack/ghaylstack/discussions), and see [support / الدعم](.github/SUPPORT.md) and [accessibility / سهولة الوصول](.github/ACCESSIBILITY.md). All security concerns belong in the [private security reporting process](SECURITY.md), never public issues.
