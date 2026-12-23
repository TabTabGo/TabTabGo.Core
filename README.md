# .NET Core Library

## Overview
This .NET 8 Core Library is designed as a foundational framework that provides essential, reusable functionalities for various .NET projects. It encapsulates abstract implementations of CRUD operations, streamlining development processes across diverse applications.

### Features
- **Abstract CRUD Repository**: Generic repository implementation for basic Create, Read, Update, and Delete operations, adaptable to various data models.
- **Abstract CRUD Services**: Business logic layer abstracting CRUD operations, enabling efficient data processing and transformations.
- **Abstract CRUD API Controllers**: Standardized API controllers for handling CRUD operations, ensuring consistency across different .NET web applications.

## What changed in 8.1.0

> **TabTabGo.Core 8.1.0 (security).** The PATCH routes of `EntityControllerBase` and `MapEntityRoutes`, and
> `BaseService.Update(id, JsonPatchDocument)`, now refuse a patch before anything is read or changed when it changes the key, the
> audit fields, `IsEnabled`, related entities or properties hidden from serialization or the database mapping (400
> `PROTECTED_PROPERTY`); replaces `ExtraProperties` as a whole or exceeds its limits (400 `EXTRA_PROPERTIES_LIMIT`); contains
> `test`, `copy` or `move` (400 `PATCH_OPERATION_NOT_SUPPORTED`) or any operation other than exactly `add`, `replace` or `remove`
> (400 `INVALID_PATCH_DOCUMENT`); or has more than 1,000 operations (400 `PATCH_TOO_MANY_OPERATIONS`). Values sent to paths that are
> not properties are stored only on the entity the request addresses, and a repeated `add` replaces the value. Applications that
> apply patches in their own code can use the same checks: call `EnsurePatchable(document)` on the service before loading the
> entity and `EnsureExtraPropertiesWithinLimits(entity)` after applying, and accept only `add`, `replace` and `remove`. `IsEnabled`
> can no longer be changed through PATCH. **Known limitation:** property protection checks the first segment of a path against the
> service's entity type. A patch that reaches a related entity through a property that is not itself an entity, or a property
> declared only on a derived entity type served through a base-type service, is not guarded yet. The JSON-object update path
> (`PatchEntityByJson`, `Update(id, JsonObject)`) no longer changes the key, the audit fields, `IsEnabled`, related entities or
> hidden properties. They are ignored, not refused, so clients that send the whole object keep working. It still replaces
> properties that the body does not contain, as before. The scoping of the PATCH lookup is unchanged in 8.1.0.

- **Public API added (nothing removed or changed):** `TabTabGo.Core.Extensions.EntityPropertyGuard`; the default interface methods
  `EnsurePatchable(JsonPatchDocument)`, `EnsurePatchable(JsonPatchDocument, scope)`, `EnsureExtraPropertiesWithinLimits(entity)` and `ApplyJson(JsonObject, entity)` on
  `IBaseService`; their overrides and the protected hooks `IsProtectedProperty` and `IsScopeDefiningProperty` on `BaseService`.
  A class that implements `IBaseService` itself keeps compiling and gets the default rules (no-op checks, default protection in `ApplyJson`), so it owns its patch checks.
- **New overload** `JsonExtensions.Populate(JsonNode, T, Func<string, bool>?)` copies like the two-argument `Populate` but skips an
  entity's protected properties. The two-argument `Populate` is unchanged and still copies every property; on 10.x it merges only
  the properties present in the body.
- **If your own code calls `HandleJsonOperator` from an `ApplyTo` error callback**, it can now throw `ApiException` 400 `EXTRA_PROPERTIES_LIMIT` (5001) when an extra-property key or value exceeds the limits; handle it like any other `ApiException` and answer 400, and save nothing.
- **Dependency floors (as in 8.0.2).** The packages require at least: Microsoft.AspNetCore.JsonPatch 8.0.34 and Microsoft.Extensions.Logging.Abstractions 8.0.3 (Core);
  Microsoft.EntityFrameworkCore and Relational 8.0.34 and LinqKit.Microsoft.EntityFrameworkCore 8.2.2 (Data.EF); Microsoft.AspNetCore.OData 8.4.1,
  Swashbuckle.AspNetCore 6.9.0 (Api); Microsoft.Extensions.Localization 8.0.34 / Localization.Abstractions 8.0.34, Caching.Abstractions 8.0.0, LinqKit.Core 1.3.2 and
  Newtonsoft.Json 13.0.4 (Country, Infrastructure, Services). EF Core 8.0.34 itself brings EF Core Abstractions 8.0.34, Microsoft.Extensions.Caching.Memory 8.0.1,
  Microsoft.Extensions.Logging 8.0.1 and DependencyInjection.Abstractions 8.0.2. Consumers that pin any of these packages must raise the pin to at least these versions
  (a lower pin fails the restore with NU1605).
- **Errors keep the 8.x shape:** `{ Message, Code }`.
- **Package validation** now compares every package with the published 8.0.2: an addition passes, a removal or break fails the pack.
- A screen that patches `IsEnabled` now gets 400 and must stop sending it.

## What changed in 8.0.2

Dependency refresh only, no code change.

- EF Core / EF Core Relational, JsonPatch, Localization and Localization.Abstractions 8.0.34.
- AspNetCore.OData 8.4.1. New default query limits: function-call depth 15, `matchesPattern` timeout 250 ms,
  select/expand nodes 500, request body 100 MB. Consumers pinned to OData 8.3.x must move to 8.4.1.
- LinqKit.Core 1.3.2; LinqKit.Microsoft.EntityFrameworkCore 8.2.2; Newtonsoft.Json 13.0.4 (Infrastructure).
- Consumers that pin EF Core or Localization at 8.0.33 get NU1605 and must align to 8.0.34. Align Microsoft.EntityFrameworkCore.Design / Tools to 8.0.34 as well (recommended, not enforced).

## What changed in 8.0.1

- **Security: exceptions never reach API clients.** `ErrorResponse.Exception`, `ErrorResponseViewModel.Exception` and
  `ResponseViewModel.Exception` are obsolete, never populated and never serialised; unexpected errors answer a generic message
  and the full exception is logged on the server.
- **`ErrorHandlingMiddleware` answers with the exception's own status code.** An `ApiException` (or the obsolete `TTGException`)
  keeps its HTTP status, code and number (it used to be 500 for everything). Bodies are `{number, code, message}`; any other
  exception is a 500 with a generic message. BookingCentral uses this middleware.
- **Patch validation is no longer inverted** (backport of B25): `EntityControllerBase.PatchEntity` answered 400 for a valid patch and
  saved an invalid one; it now rejects an invalid patch with 400 `INVALID_PATCH_REQUEST` and saves a valid one. The minimal-API PATCH
  route carries the same one-line fix, but the route table cannot start on 8.x (see the known issue below).
- `TabTabGo.Core.Infrastructure` is back (the three `TabTabGo.Core.Infrastructure.Data` interfaces of 8.0.0-alpha-2), as a
  compatibility-only package.

## Known issues in 8.0.x

**Known issue (D-12): `MapEntityRoutes` does not start on 8.x.** Building the endpoints throws `InvalidOperationException: Body was
inferred but the method does not allow inferred body parameters`, because AspNetCore.OData 8.x has no minimal-API binding for
`ODataQueryOptions<T>` (added in 9.4.0). This affects every 8.0.x release. Use `EntityControllerBase`, or move to TabTabGo.Core.Api
10.0.0 (AspNetCore.OData 9.5.0).

## Getting Started

### Prerequisites
- .NET 8 SDK
- Familiarity with C# and .NET project structures

### Installation
To include this Core Library in your .NET project, add it as a dependency in your `csproj` file or use the package manager. Replace `YourProjectName` with your actual project's name.

```bash
dotnet add YourProjectName package CoreLibraryName --version x.x.x
```
Or you can manually clone the repository and reference it in your project.

### Usage
TBA

### Contributing
Contributions to the Core Library are greatly appreciated. Please read CONTRIBUTING.md for details on our code of conduct and the process for submitting pull requests to us.

### License
This project is licensed under the MIT License.

