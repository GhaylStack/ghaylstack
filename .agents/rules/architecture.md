# Architecture and boundaries

Read this before modifying src/Modules/, src/Host/ or src/BuildingBlocks/.

1. GhaylStack uses a modular monolith with Vertical Slice-style versioned features. Inspect a neighboring module and mirror its actual structure rather than creating speculative abstractions.
2. Each business domain has a runtime project and a Contracts project. Cross-module dependencies must target public Contracts; do not add runtime-to-runtime references.
3. Existing modules: Auditing, Billing, Catalog, Chat, Files, Identity, Multitenancy, Notifications, Organizations, Reporting, Tickets, Webhooks and Workflows. Check whether a requested capability belongs in one of them first.
4. For a new module, inspect CatalogModule.cs and the API and DbMigrator Program.cs files. Both hosts register Mediator assemblies and module assemblies; wire both, then verify DI and architecture tests. Never claim a fixed count of registration sites without inspecting current code.
5. Modules use versioned endpoint groups and explicit authorization. Locate permission metadata in contracts and enforce checks in the API; client route guards provide UX only.
6. Shared frameworks in src/BuildingBlocks/ have wide blast radius. Modify only with a written necessity, API compatibility analysis and focused tests.
7. Preserve existing Aspire resource names, Web API composition, seeding ownership in DbMigrator and SQL migration separation.
8. External services are deployed by explicit local or infrastructure configs; no hidden runtime NuGet package replacing owned source.

Review with:

    dotnet build src/GhaylStack.slnx -c Release -warnaserror
    dotnet test src/Tests/Architecture.Tests/Architecture.Tests.csproj -c Release

For new or altered modules also run affected integration tests with Docker available. Record any environment constraints explicitly.
