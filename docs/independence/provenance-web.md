# Web, script and asset provenance comparison

The baseline is `8ba1565bdec4e6360fae0c0ca2978efc185b7490`. A path match is evidence for review, not a verdict. Keep the first import, authorship history and all required attributions. Combine this pass with the [Roslyn review](provenance-csharp.md) and [repository census](repositories.md).

## Reproduction

Use the TypeScript compiler installed from the reviewed admin lockfile. The recorded run used 6.0.3. Do not use a compiler, hook or configuration supplied by an untrusted revision. From the starter checkout run the following commands with a job file outside the checkout and an unused evidence directory.

```sh
node tools/independence/compare/trees.cjs clients/admin/node_modules/typescript/lib/typescript.js --test
node tools/independence/compare/trees.cjs clients/admin/node_modules/typescript/lib/typescript.js ../comparison.json
```

An example job with the four comparison pins follows. Add one target per repository, with a local Git checkout path and its independently inventoried revision. Keep restricted inventories and output in a separate location.

```json
{
  "references": [
    { "repo": "../dotnet-starter-kit", "commit": "723293c7a1337f7eb968e7f68afb6df7e8dadbf7" },
    { "repo": "../dotnet-starter-kit", "commit": "44b952ef9585421c110b01703cd71e9a0f91de02" },
    { "repo": "../dotnet-starter-kit", "commit": "44412b23675b76fc38ddc8eefba93f60f0127be0" },
    { "repo": "../dotnet-starter-kit", "commit": "7d4ba8fb6d86f9c20b6419e6b48ff47f94a9cdb7" }
  ],
  "targets": [
    { "name": "ghaylstack", "repo": ".", "commit": "8ba1565bdec4e6360fae0c0ca2978efc185b7490" }
  ],
  "out": "../comparison-evidence"
}
```

All tracked Git objects get an exact object check, independent of path. Eligible UTF-8 text up to 4 MiB gets a line-ending and initial BOM insensitive check. The comparator preserves identifier spelling and literal values in the exact token lane. It generates a second token fingerprint with consistent identifier numbering and a separate ordered syntax tree shape. Fingerprints of function shapes start at 50 nodes. The ordered calls and control operations provide corroborating signals. An API-only match is insufficient for attribution. Non-script text uses lexical runs, without a parser. Each row retains evidence and limitations. The JSON summary includes the SHA-256 of the JSON Lines record stream.

## Recorded initial findings

| Scope | Identical Git objects | Matching tokens | Matching AST shape | Function shape | No conclusive signal |
| --- | ---: | ---: | ---: | ---: | ---: |
| Admin scripts | 77 | 8 | 51 | 38 | 16 |
| Dashboard scripts | 62 | 7 | 54 | 64 | 34 |
| Mobile scripts | 0 | 0 | 0 | 0 | 21 |
| Other scripts | 0 | 0 | 0 | 0 | 2 |

These exclusive columns classify the first matching lane for the 434 tracked JS and TS paths, including tests and configuration. There were no JS or TS parser failures. The comparator inspected 3,198 tracked paths overall. The initial evidence record stream digest is `ea97672267487dbef9fe99347c49643a2cb6111fd8e5b6f89ecff15848f34969`.

The admin API client at `clients/admin/src/lib/api-client.ts` and the dashboard chat list at `clients/dashboard/src/pages/chat/message-list.tsx` have a single originating path commit in this history, the initial import `2b90185e8e255a051c1131efc5fde0c5a87ae735`. Their blobs are `9bb84e56e4a8b706f4543a85cdf92059211bd3cb` and `97829a7274ebceeadc6e960f355e3c77214cd30e` respectively at both the audit anchor and the matching upstream tag. Manual review found application-specific logic, including ProblemDetails rendering for multiple validation shapes and the virtualized feed with reply, grouping, jump and unread behavior. This is stronger evidence than a common import or a generic hook signature. Treat both as inherited until replaced. The file preview dialog also matches blob `5fdf964998cc858cc8db3cc83774a1399eb18c8a` and needs its own behavior review.

A syntax match can be generic code, generated scaffolding or licensed third-party material. Identifier mapping is lexical and does not resolve shadowing or imports. Renaming, splits, minification, bundling, generated files, translated code and binary resources require additional checks. Unmatched files stay unverified until independently traced. The 21 unmatched mobile scripts do not establish independence. Never use this table alone to approve a release.
