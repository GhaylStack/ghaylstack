# ADR 0003 · Independent implementations and evidence boundaries

**Proposed for the 2.0 review**

## Decision

Keep the existing native .NET solution, modular hosts and versioned public contracts. Application modules own their runtime, data context, policies and handlers. Only their explicit Contracts projects carry values across module boundaries. Register a module separately in each host that needs it. Exclude infrastructure from request DTOs. Keep the generated application source available to its owner.

Two teams work on a replacement. The specification team records observable outcomes, errors, tenant scope, affected consumers, persisted bytes and retry semantics against a pinned source. The implementation team receives those facts and public declarations in an isolated sparse worktree. No implementation or original test body belongs in the handoff. Capture the before and after blob IDs, helper files, author receipt and independent acceptance evidence during intake. A shared repository and a sparse checkout provide process separation only. Record any source exposure and repeat a compromised implementation in a fresh context.

## Verification

Compare the submitted tree with the baseline and the upstream reference versions before classification. Whole-file and token comparisons find some direct derivatives. Inspect syntax, bound symbols, control flow, call sites, assets, packaged source and resolved dependencies separately. Record framework conventions, generated code and authorized third-party material with evidence. A changed fingerprint only removes that particular exact match. Keep unresolved origins marked `UNVERIFIED`.

A reviewer independent of the author must check the resulting behavior and provenance. The [release control](../../independence/release-lock.md) binds reviews to the exact source and release identity. New commits require a new decision. Preserve attribution even during rejection and replacement.

## Consequences

The same functionality may require a separately isolated historical tool for data conversion. It needs its own reviewed distribution boundary and rollback test. Do not embed an inherited runtime in the release, allow an unverified archive or treat a renamed symbol as proof of independence.
