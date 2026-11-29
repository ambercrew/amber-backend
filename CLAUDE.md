# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Commands

```bash
# Build
dotnet build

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

**Repositories** implement `IRepository` (marker interface) and extend `UnitOfWorkRepositoryBase`, which provides `SaveChangesAsync()`. All `IRepository` implementations are auto-registered as Scoped via `AddAllImplementationsForInterface()`. Same pattern applies to `IDomainService` and `IApplicationService`.

## Testing

Unit tests use **MSTest** + **NSubstitute** (mocking) + **AwesomeAssertions** (fluent). Integration tests use `WebApplicationFactory<Program>` with `AmberWebApplicationFactory`, which swaps the real PostgreSQL `DbContext` for an in-memory SQLite one and auto-creates the schema. Base classes `IntegrationTestBase` and `RepositoryTestBase` handle setup/teardown.

Architecture tests in `Amber.Domain.Tests` use **NetArchTest.Rules** to enforce layer dependency rules.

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

A sign-in starts a `UserSession` (`Amber.Domain/Users/Entities/UserSession.cs`), which is one refresh token family: a 15-minute access token carrying a `session_id` claim, plus an opaque `{sessionId}.{secret}` refresh token, of which only the current and previous hashes are stored. `POST /auth/refresh` rotates it; presenting any older token revokes the session, except a retry of the last rotation within `UserSession.RetryGracePeriod`. `JwtAuthEvents` checks every token with one primary-key lookup of its session joined to its user (`IUserSessionRepository.GetAuthStateIfExistsAsync`), rejecting one whose session is revoked or gone, or that was issued before the user's `SignOutDate`, so a sign-out ends a session's access tokens at once too. Sign-out ends one session, while sign-out-all and a password change move `SignOutDate` (which also ends every session started before it) and revoke every session.

Every access token belongs to a session: `JwtAuthEvents` rejects one without a `session_id`, which is how the old clients' 60-day tokens now fail. Sign-in, sign-up and Google sign-in return 426 unless the client sends `X-Supports-Refresh-Tokens`, so old clients are told to update instead of being signed out every 15 minutes.

To keep a refresh from beating a sign-out, the sign-out date and the session revokes are saved together, `RevokedAt` is a concurrency token next to `RefreshTokenHash`, and a token minted for an existing session (refresh, verify-email) is stamped with a time from before the session was last checked, never one after. The session revoke, not that timestamp, is what reliably ends a raced token, since the two times can come from API instances whose clocks drift.

## Sync

Cell-level, offline-first sync (modeled on the desktop client's Rust CRDT engine), replacing the old whole-blob `SyncedEntity` model. `Amber.Domain/Sync/Entities/SyncCell.cs` is keyed by `(UserId, Table, RowId, Column)` and resolves conflicts last-write-wins via `Hlc` (a fixed-width, lexicographically sortable clock string). `SyncCellId` bundles the key for domain code but isn't itself EF-mapped — EF Core can't key on complex/owned properties, so the four components stay flat columns on `SyncCell`; only use `.Id.*` on already-materialized collections, never inside an `IQueryable` predicate.

Flow: `SyncController` (`POST /push`, `GET /pull`, protobuf wire format, user always from `GetSignedInUserId()`) → `PushChangesCommand`/`PullChangesQuery` → `ISyncCellRepository`, whose `TryUpsertCellsAsync` applies LWW upserts (and drops cells older than a new tombstone) in a single `SaveChanges`, rejecting up front a batch that would grow the user's storage past `SyncConfiguration.MaxStoragePerUserInBytes`. Each push runs in one transaction that first locks the user's `UserSyncState` row (a no-op `UPDATE`, since SQLite has no `FOR UPDATE`), so pushes for one user are serialized across API instances; that row also holds the user's `LastServerSeq` and `UsedStorageInBytes` counters, which must change in the same transaction as the cells. `(UserId, ServerSeq)` is unique. So a push's seqs are one unbroken run, which it returns (`PushedServerSeqs` → protobuf `PushResponse`), letting the client skip pulling its own cells back.
