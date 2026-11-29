---
name: amber-backend-coding-standards
description: >
    The amber-backend's coding standards and the maintainer's preferences for writing C#/.NET code
    in this repository. Use this skill whenever writing, refactoring or reviewing code here, and
    especially when (1) about to keep state in a `static` field, a singleton or anything shared
    between requests, (2) deciding which project and folder a new class goes in, (3) about to add a
    NuGet package or hand-write something ASP.NET Core, EF Core or an installed library may already
    provide, (4) adding an entity, ID, command, query, endpoint, exception or background job, or
    (5) writing or changing one of the backend's skills in `.claude/skills/`.
---

# Amber backend coding standards

These apply on top of CLAUDE.md. When a rule here conflicts with what nearby code does, follow
the rule, since old code that breaks it isn't a pattern to copy.

## No global mutable state

Don't keep mutable state in a `static` field or property, or in a class you `new` up once and
share by hand. It outlives requests and tests, leaks between test cases and can't be injected.

| State                         | Where it goes                                                                |
| ----------------------------- | ---------------------------------------------------------------------------- |
| One request's                 | A local, or a Scoped service (repositories and `AmberContext` are Scoped)    |
| App-lifetime, one instance    | A Singleton registered in `Amber.WebApi/Program.cs` (`AsyncKeyedLocker<Username>`, configuration objects) |
| Shared by every API instance  | The database                                                                 |

The API runs as **several instances**, so anything that must hold across them (serializing a
user's pushes, a sign-out beating a refresh) is done in PostgreSQL: a row lock, a unique index or
a concurrency token. An in-memory lock (`AsyncKeyedLocker`) only covers one instance, so use it
only where that's good enough, as `ResendEmailVerificationCodeCommandHandler` does.

Immutable statics are fine: `const`s, `static readonly` values (`InactivityThreshold`,
`UserSession.RetryGracePeriod`) and `[GeneratedRegex]` patterns.

## Prefer built-in solutions; ask before adding your own

Before writing something yourself, check, in this order:

1. **The project.** Existing base classes and helpers (`ValueObject`, `IEntityId`,
   `UnitOfWorkRepositoryBase`, `ControllerBaseExtensions`, `DefaultExceptionHandler`,
   `AddAllImplementationsForInterface`), and `Amber.TestUtils` for tests.
2. **ASP.NET Core and .NET.** Rate limiting, `IExceptionHandler` + `ProblemDetails`, options binding,
   `BackgroundService`, `IMeterFactory`, `TimeProvider`, `System.Text.Json`, request size limits.
3. **EF Core.** `ExecuteUpdateAsync`/`ExecuteDeleteAsync`, value converters, concurrency tokens,
   `FromSql`. FlexLabs Upsert is installed too.
4. **Installed libraries.** LiteBus (CQRS), AsyncKeyedLock, BCrypt.Net, Google.Apis.Auth,
   Google.Protobuf, LettermintDotNet (email), and in tests MSTest, NSubstitute, AwesomeAssertions
   and NetArchTest.

If none of these covers it, **stop and ask the user** before adding a NuGet package or writing a
substantial custom implementation (a parser, a cache, a scheduler, a custom middleware). Say what
you looked for, what's missing, and the options (a package, with how well maintained it is, or
custom code). Small glue code that composes built-ins doesn't need asking.

Package versions live only in `Directory.Packages.props` (central package management), never in a
`.csproj`. CI fails the build on a package with a known vulnerability, including transitive ones.

## Where code goes

Each feature (`Users`, `Sync`) has the same folders in every layer it touches:

| What                                         | Where                                                                           |
| -------------------------------------------- | ------------------------------------------------------------------------------- |
| Entities / value objects (incl. IDs)         | `Amber.Domain/<Feature>/Entities/` / `ValueObjects/`                            |
| Repository interfaces                        | `Amber.Domain/<Feature>/Repositories/`                                          |
| Domain services (logic across entities)      | `Amber.Domain/<Feature>/Services/`, implementing `IDomainService`               |
| Settings bound from `appsettings.json`       | `<Layer>/<Feature>/Configurations/`, in the innermost layer that reads them     |
| A command or query and its handler           | `Amber.Application/<Feature>/Commands/<Name>/` / `Queries/<Name>/`              |
| An exception a handler throws                | Beside that handler; WebApi-only ones in `Amber.WebApi/Exceptions/`             |
| Application DTOs                             | `Amber.Application/<Feature>/Dto/`                                              |
| Interfaces for outside systems (email, Google) | `Amber.Application/<Feature>/Services/`, implementing `IApplicationService`   |
| Their implementations                        | `Amber.Infrastructure/<Feature>/Services/`                                      |
| Repository implementations                   | `Amber.Infrastructure/<Feature>/Repositories/`                                  |
| EF mappings                                  | `Amber.Infrastructure/Database/EntityConfigurations/<Entity>TypeConfiguration.cs` |
| Background jobs                              | `Amber.Application/<Feature>/BackgroundJobs/`                                   |
| Controllers / request and response DTOs      | `Amber.WebApi/<Feature>/` / `Amber.WebApi/<Feature>/Dto/`                       |
| Tests                                        | The matching `*.Tests` project, at the source's path                            |

`ArchitectureTests` (`Amber.WebApi.Tests`) enforce some of this: controllers reference neither
services nor repositories, and every `*Service` class implements `IDomainService` or
`IApplicationService`. (`PushChangesCommand` sits directly in `Sync/Commands/`; new commands get
their own folder.)

## Project rules to check

CLAUDE.md explains the patterns; these are what a review should catch.

- **IDs:** a per-entity `UserId`-style struct, never a bare `Guid`, unwrapped with `.Value` only at
  the edges. A new ID type gets a `HaveConversion` line in `AmberContext.ConfigureConventions`.
- **Controllers** are thin: take the user from `this.GetSignedInUserId()` (or
  `GetSignedInUserUsername()`), never from the request body, send one command or query, and map the
  result. They declare each status code with `[ProducesResponseType]`.
- **Errors:** throw an exception and map it to a status code in `DefaultExceptionHandler`'s switch;
  anything unmapped becomes 400. Don't return error codes by hand from a controller.
- **Repositories:** `Get…IfExistsAsync` returns `null` when nothing matches, `Get…Async` throws.
  Every write that must be atomic happens in one `SaveChangesAsync` (or one transaction).
- **EF queries:** keep predicates translatable; don't call domain helpers or `SyncCell.Id` inside
  an `IQueryable`. A model change needs a migration, and
  `dotnet ef migrations has-pending-model-changes --startup-project ./Amber.WebApi --project ./Amber.Infrastructure`
  must say there are none.
- **Time:** always UTC. Entity methods take `now` as a parameter (`UserSession.TryRotate`,
  `User.RequestVerificationCodeResend`) instead of reading the clock, so they're testable.
- **Async:** methods returning a `Task` end in `Async` (the threading analyzers check it). Pass a
  `CancellationToken` through in new endpoints and handlers that do I/O.
- **Background jobs:** a `BackgroundService` that opens a scope per run with `IServiceScopeFactory`
  (repositories are Scoped), catches and logs its errors so the loop survives, and is registered with
  `AddHostedService` in `Program.cs`.
- **Style:** `var` everywhere (an `.editorconfig` warning), CSharpier formatting (the pre-commit
  hook), nullable reference types on, and no new build warnings.
- **Comments:** one or two lines that keep the reason. A `<summary>` explains a member's contract;
  anything longer belongs in a skill or CLAUDE.md.
- **Tests:** `MethodName_Scenario_ExpectedResult`, with `// Arrange`, `// Act` and `// Assert`
  sections. Repository tests run against SQLite (`RepositoryTestBase`), so raw SQL must work on both
  SQLite and PostgreSQL.
- **Commits:** Conventional Commits (`feat:`, `fix:`, `perf:`, `build:`, with an optional scope
  such as `feat(auth):`).

## Writing skills

Use `skill-creator` for how to write a skill. For the backend's own:

- They're real directories in `.claude/skills/`. Third-party skills go in `.agents/skills/`,
  symlinked into `.claude/skills/` and pinned in `skills-lock.json`. Add one with
  `npx skills add <owner/repo> -s <skill>`, then `npx skills experimental_install -a claude-code`.
- Write the rules the code doesn't make obvious, with their reasons, and name files and symbols
  exactly in backticks so they can be searched for. Check every name still exists when changing a
  skill, and update a skill in the same change as the code it describes.
- List a new skill in CLAUDE.md's Skills section, and cut the CLAUDE.md section it covers down to a
  summary plus "Load the `<name>` skill before changing it".

## Checklist before finishing

- [ ] No new mutable `static`, and nothing cross-instance kept in memory.
- [ ] No new NuGet package or custom replacement for a built-in without the user's go-ahead.
- [ ] New code is in the folder the table above gives, and the project rules hold for it.
- [ ] `dotnet build` has no new warnings, and `dotnet test` passes.
- [ ] A model change has its migration, and `has-pending-model-changes` reports none.
