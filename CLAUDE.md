# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Commands

```bash
# Build
dotnet build

# Start local PostgreSQL and S3-compatible storage (SeaweedFS, standing in for Hetzner).
# S3BlobStorageServiceTests run against that storage, and are skipped when it's down.
docker compose -f docker-compose.local.yml up -d

# Run (watch mode)
dotnet watch --project ./Amber.WebApi

# Run all tests
dotnet test

# Run a single test
dotnet test --filter "ClassName.TestMethodName"

# Run a specific project's tests
dotnet test Amber.WebApi.IntegrationTests

# EF Core migrations
dotnet ef migrations add {MigrationName} --startup-project ./Amber.WebApi --project ./Amber.Infrastructure
dotnet ef database update --startup-project ./Amber.WebApi --project ./Amber.Infrastructure
```

CSharpier runs automatically as a pre-commit hook via Husky.Net. To format manually: `dotnet csharpier format .`

## Skills

Load the matching skill in `.claude/skills/` before working in its area:

- `amber-backend-coding-standards` — **always**, when writing or reviewing code: no global mutable state, where each kind of class goes, built-ins first and ask before adding a NuGet package or custom replacement
- `auth-sessions` (sign-in, tokens, refresh sessions, sign-out), `cloud-sync` (push/pull of sync cells)
- `skill-creator` — when creating, changing or reviewing a skill, with the backend's rules in `amber-backend-coding-standards`' "Writing skills"
- `dotnet-backend-patterns` — general C#/.NET backend practices (async, DI, EF Core, testing), alongside `amber-backend-coding-standards`
- `skill-creator` and `dotnet-backend-patterns` are third-party, installed with `npx skills` into `.agents/skills/` (symlinked here, pinned in `skills-lock.json`); update with `npx skills update -p`, don't edit them by hand

CLAUDE.md and the backend's own skills win over the third-party ones. From `dotnet-backend-patterns`, skip: the `Result<T>` pattern (handlers throw, and `DefaultExceptionHandler` maps exceptions to status codes); `IOptions<T>` (settings classes are bound in `Program.cs` and registered as singletons); xUnit and Moq (tests use MSTest, NSubstitute and AwesomeAssertions, named and structured as below); its folder layout (see `amber-backend-coding-standards`); and Dapper, Redis and caching layers, which aren't installed — ask before adding any.

When a change alters what one of these skills describes, update the skill in the same change.

## Architecture

Clean Architecture with CQRS across four layers:

- **Amber.Domain** — Entities, value objects, repository interfaces. No dependencies on other layers.
- **Amber.Application** — CQRS commands/queries/handlers, DTOs, application services. Depends only on Domain.
- **Amber.Infrastructure** — EF Core `AmberContext` (PostgreSQL), repository implementations, email, background jobs. Depends on Domain and Application.
- **Amber.WebApi** — Controllers, middleware, DI wiring, rate limiting, JWT bearer auth. Depends on all layers.

**Test projects:** `Amber.Domain.Tests`, `Amber.Application.Tests`, `Amber.Infrastructure.Tests`, `Amber.WebApi.Tests` (unit), `Amber.WebApi.IntegrationTests` (full HTTP stack with SQLite in-memory).

## CQRS with LiteBus

Commands and queries are mediated via **LiteBus**. All handlers are auto-registered from the `Amber.Application` assembly.

Feature folders live under `Amber.Application/{Feature}/Commands/{Name}/` and `.../Queries/{Name}/`. Each folder contains the command/query record and its handler:

```csharp
// Command
public record UpdateUserCommand(UpdateUserInformationDto Dto, Username Username) : ICommand;

// Handler
public class UpdateUserCommandHandler(IUserRepository userRepository) : ICommandHandler<UpdateUserCommand>
{
    public async Task HandleAsync(UpdateUserCommand command, CancellationToken cancellationToken = default) { ... }
}
```

Queries return a result via `IQuery<TResult>` and `IQueryHandler<TQuery, TResult>`.

## Domain Patterns

**Value objects** extend `ValueObject`, are immutable (`init`), validate in the constructor, and implement `GetEqualityComponents()`. Use them as strongly-typed parameters instead of primitives (`Username`, `Email`, `HashedPassword`, etc.).

**Entities** have a private parameterless constructor for EF Core, immutable IDs/creation properties via `init`, and expose domain logic as methods.

**IDs** are per-entity `readonly record struct`s implementing `IEntityId<TSelf, TValue>` (`Amber.Domain/Common/IEntityId.cs`), never a bare `Guid`: `UserId`, `UserSessionId`, including foreign keys like `UserSession.UserId`. Create new ones with `UserId.New()`. A new ID type copies `UserId.cs` (keeping its `[JsonConverter]` attribute, so the API sends the bare value) and gets one `HaveConversion` line in `AmberContext.ConfigureConventions`; Swagger maps every Guid-backed ID to a uuid string automatically. Unwrap with `.Value` only at the edges (raw SQL parameters, claim parsing, format strings).

**Repositories** implement `IRepository` (marker interface) and extend `UnitOfWorkRepositoryBase`, which provides `SaveChangesAsync()`. The exception is `UserBlobRepository`, which saves only inside `RunLockedAsync`, under the user's lock. All `IRepository` implementations are auto-registered as Scoped via `AddAllImplementationsForInterface()`. Same pattern applies to `IDomainService` and `IApplicationService`.

## Testing

Unit tests use **MSTest** + **NSubstitute** (mocking) + **AwesomeAssertions** (fluent). Integration tests use `WebApplicationFactory<Program>` with `AmberWebApplicationFactory`, which swaps the real PostgreSQL `DbContext` for an in-memory SQLite one and auto-creates the schema. Base classes `IntegrationTestBase` and `RepositoryTestBase` handle setup/teardown.

Architecture tests (`Amber.WebApi.Tests/ArchitectureTests.cs`) use **NetArchTest.Rules** to enforce layer dependency rules.

Coverage is collected via Coverlet (XPlat format). Minimum threshold is 70%; DTOs, exceptions, and migrations are excluded.

### Test method naming

`MethodName_Scenario_ExpectedResult` — all three segments required:

```csharp
HandleAsync_NewEntitiesSizeExceedsMax_ThrowsInsufficientStorageException
CalculateStorageForEntitiesInBytesAsync_SomeEntityIdsMatch_ReturnsSumOfMatchingEntities
```

### Test structure

Each test is divided into three sections with `// Arrange`, `// Act`, `// Assert` comments. Leave a blank line between sections. For combined Act & Assert (e.g. `ThrowsExactlyAsync`), use a single `// Act & Assert` comment:

```csharp
[TestMethod]
public async Task HandleAsync_Scenario_ExpectedResult()
{
    // Arrange

    ...

    // Act

    var actual = await _handler.HandleAsync(command);

    // Assert

    actual.Should()...;
}
```

## Auth

A sign-in starts a `UserSession`: a 15-minute access token carrying a `session_id` claim, plus a rotating `{sessionId}.{secret}` refresh token (`POST /auth/refresh`), of which only hashes are stored. `JwtAuthEvents` checks every token against its session and the user's `SignOutDate`, so ending a session ends its access tokens at once. Sign-out-all and a password change go through `IUserSignOutService`. Sign-in endpoints return 426 without `X-Supports-Refresh-Tokens`. Load the `auth-sessions` skill before changing any of it: its saves are ordered to keep a refresh from beating a sign-out.

## Sync

Cell-level, offline-first sync with the desktop app: `SyncCell`s keyed by `(UserId, Table, RowId, Column)`, resolved last-write-wins by `Hlc` (compared part by part with `Hlc.IsAfter`, never as strings). `SyncController` (`POST /push`, `GET /pull`, protobuf, user always from `GetSignedInUserId()`) → `PushChangesCommand`/`PullChangesQuery` → `ISyncCellRepository`. Each push locks the user's `UserSyncState` row, applies the cells and the user's counters in one transaction, enforces `SyncConfiguration.MaxSyncCellsStoragePerUserInBytes`, and returns the unbroken run of `ServerSeq`s it wrote. Load the `cloud-sync` skill before changing it; its wire format is shared with the desktop app.
