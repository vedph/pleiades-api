# Pleiades Developer Guide

This guide is for developers who want to run the Pleiades services, seed their data, call the API, or add the Pleiades endpoints to their own ASP.NET Core API. For building a database from the Pleiades JSON data, the database schema, text indexing and searching, and the full API reference, see [README.md](README.md). Pleiades follows the shared data service architecture described in the developer guide of the `Fusi.Api.DataServices` solution (its `DEVELOPER.md`).

- [Pleiades Developer Guide](#pleiades-developer-guide)
  - [1. Overview](#1-overview)
    - [How It Is Meant to Be Used](#how-it-is-meant-to-be-used)
    - [Components](#components)
  - [2. Data Workflow](#2-data-workflow)
  - [3. Seeding Data](#3-seeding-data)
    - [With the CLI](#with-the-cli)
    - [Automatically, from the API](#automatically-from-the-api)
    - [What the Import Does](#what-the-import-does)
    - [When Data Are Ready](#when-data-are-ready)
  - [4. API Endpoints](#4-api-endpoints)
  - [5. Adding Pleiades to Your Own API](#5-adding-pleiades-to-your-own-api)
    - [Minimal Setup](#minimal-setup)
    - [Options](#options)
    - [Binding Options from Configuration](#binding-options-from-configuration)
    - [Startup, Seeding and Logs](#startup-seeding-and-logs)
    - [Status and Health](#status-and-health)
    - [Docker](#docker)
  - [6. The Standalone API](#6-the-standalone-api)
  - [7. Using Pleiades as a Library](#7-using-pleiades-as-a-library)
  - [8. Working on the Solution](#8-working-on-the-solution)
  - [9. Upgrading from 4.0](#9-upgrading-from-40)

## 1. Overview

The Pleiades services provide lookup, text, spatial and temporal search, and place details over the [Pleiades](https://pleiades.stoa.org) gazetteer, stored in PostgreSQL with PostGIS.

### How It Is Meant to Be Used

- as a **standalone API** (`PleiadesApi`), usually from a Docker image, with accounts, rate limiting and auditing;
- **integrated** into another ASP.NET Core API, with `AddPleiadesServices`;
- as a **library**, using `IQuickSearch` (`Pleiades.Search`) directly;
- via the **CLI tool** (`pleitool`), which builds a database from the Pleiades JSON data, exports it into binary table dumps, and imports these dumps into another database.

### Components

| project                    | contents                                                                                                       |
| -------------------------- | -------------------------------------------------------------------------------------------------------------- |
| `Pleiades.Core`            | core models                                                                                                    |
| `Pleiades.Ef`              | EF model and the database schema (`PleiadesDbSchema`)                                                          |
| `Pleiades.Ef.PgSql`        | PostgreSQL components, and `PleiadesSeeder` (used by the API and the CLI, derived from `PgSqlDumpSeeder` in `Fusi.Api.DataServices.PgSql`, which also has the binary dump importer `BinaryDumpImporter`) |
| `Pleiades.Index`           | text indexing                                                                                                  |
| `Pleiades.Migration`       | import from the Pleiades JSON graph                                                                            |
| `Pleiades.Geo`             | geometry validation                                                                                            |
| `Pleiades.Search`, `Pleiades.Search.PgSql` | search (`IQuickSearch`, `PgSqlQuickSearch`)                                                    |
| `Pleiades.Api.Controllers` | place and search controllers, `AddPleiadesServices`, `PleiadesServicesOptions`, `PleiadesStatus`               |
| `PleiadesApi`              | standalone API host, with accounts                                                                             |
| `pleitool`                 | CLI tool                                                                                                       |

## 2. Data Workflow

Building a Pleiades database from the JSON data takes several steps and some time (see [README.md](README.md#procedure)):

1. `pleitool import-graph`: import the JSON graph;
2. `pleitool index`: build the text index;
3. `pleitool pop-spatial`: populate the spatial columns;
4. `pleitool export`: export the resulting tables into binary dumps (`NNNNN_table.bin`).

The dumps are then the **seed source** for any other database: they are imported in minutes, either by the API at startup or by `pleitool import-dump`.

## 3. Seeding Data

### With the CLI

```sh
pleitool import-dump <SOURCE_DIR> [-d <DB_NAME>] [-f]
pleitool info [-d <DB_NAME>]
```

| option        | default    | meaning                                                                                  |
| ------------- | ---------- | ---------------------------------------------------------------------------------------- |
| `SOURCE_DIR`  | –          | the directory with the binary dump files                                                 |
| `-d`, `--db`  | `pleiades` | the database name                                                                        |
| `-f`, `--force` | false    | import even when the database already has places (the dumped tables are cleared first)   |

- `import-dump` uses the same seeder as the API. It creates the database if missing, then imports the dumps when it has no places. A database with places is left untouched (exit code 0), unless you add `--force`.
- `info` shows whether the database is ready (it has places), without changing anything. It returns 0 when ready and 3 when not.

The connection string template is `ConnectionStrings:Default` in `pleitool/appsettings.json`, where `{0}` is the database name. It can be overridden with the `ConnectionStrings__Default` environment variable.

### Automatically, from the API

When the API starts, the initialization service checks the database in the background:

- if it has places, the API is ready;
- otherwise, if the data directory contains dump files, the API creates the database (if missing) and imports them;
- otherwise the state is "unavailable", and the log and status explain why (no data directory, directory not found, or no dump files in it, listing its entries).

The API serves requests right away; Pleiades endpoints return 503 until the data are ready.

### What the Import Does

1. **Create** the database from the Pleiades schema, if missing. The schema includes the auth tables and requires the `postgis` and `pg_trgm` extensions. Then **ensure** the text index tables.
2. **Drop** the text index secondary indexes, so that they are built once at the end.
3. **Import** all the dump files in their numeric order, in a **single transaction**. Non-empty target tables are cleared first, the PostGIS `spatial_ref_sys` table is skipped, and sequences are synchronized with the imported IDs. When run as a superuser, foreign keys are not checked while importing.
4. **Recreate** the secondary indexes, and `ANALYZE`.

### When Data Are Ready

The data are ready when the database has places. As the import runs in a single transaction, a failed or interrupted import leaves no places, so the next start (or `import-dump`) repeats it.

A database which exists without the `place` table (e.g. a failed creation) is recreated, but only if all its tables belong to Pleiades. A database which also contains other tables, e.g. because of a wrong connection string, is never changed: the seeder fails with an explicit message.

## 4. API Endpoints

The endpoints are documented in [README.md](README.md#api-reference). The data endpoints (`api/lookup`, `api/qsearch`, `api/places/...`) return `503` with problem details while data are not ready, with a `Retry-After` header while initializing or seeding.

`GET api/pleiades/status` always works:

```json
{
  "name": "Pleiades",
  "state": "Ready",
  "message": "Database pleiades has 41023 places",
  "since": "2026-11-29T10:02:41.12Z",
  "metadata": { "places": "41023" },
  "isReady": true
}
```

The state is one of `Initializing`, `Seeding`, `Ready`, `Unavailable`, `Failed`.

## 5. Adding Pleiades to Your Own API

### Minimal Setup

Reference the `Pleiades.Api.Controllers` package. Then, in `Program.cs`:

```cs
using Pleiades.Api.Controllers;

builder.Services.AddPleiadesServices(builder.Configuration);
// ...
app.MapControllers();
```

`AddPleiadesServices` registers:

- `PleiadesServicesOptions`;
- `IQuickSearch` (`PgSqlQuickSearch`, a stateless thread-safe singleton);
- the seeder (`PleiadesSeeder`);
- the status (`PleiadesStatus`, also as `DataServiceStatus`);
- the health check `pleiades`;
- the background service which creates the database and imports the dumps, unless `EnableAutoInitialization` is false;
- the place, search and status controllers, as an application part.

Calling it more than once has no further effect.

The Pleiades endpoints are anonymous, and they keep their routes (`api/lookup`, `api/qsearch`, `api/places/{id}`, `api/places/{id}/nearby`, `api/pleiades/status`). Make sure they do not collide with your API's routes. The accounts, rate limiting and auditing of the standalone API are not included.

### Options

| option                            | default | meaning                                                                                        |
| --------------------------------- | ------- | ---------------------------------------------------------------------------------------------- |
| `ConnectionString`                | –       | PostgreSQL (with PostGIS) connection string, including the database name (required)            |
| `DataDirectory`                   | null    | directory with the binary dumps to import when the database has no places                      |
| `EnableAutoInitialization`        | true    | check, create and seed the database at startup. When false, the data are assumed to be ready  |
| `InitializationDelaySeconds`      | 0       | delay before initialization                                                                    |
| `InitializationRetryCount`        | 10      | attempts to reach the database (transient errors only)                                         |
| `InitializationRetryDelaySeconds` | 3       | delay between attempts                                                                         |
| `StopOnInitializationFailure`     | true    | stop the host when initialization fails                                                        |

### Binding Options from Configuration

`AddPleiadesServices(IConfiguration)` binds the `Pleiades` section, using `ConnectionStrings:Pleiades` when the section has no `ConnectionString`. An optional delegate can further change the options after binding:

```json
{
  "ConnectionStrings": {
    "Pleiades": "Host=localhost;Username=postgres;Password=postgres;Database=pleiades"
  },
  "Pleiades": {
    "DataDirectory": "/var/pleiades",
    "StopOnInitializationFailure": false
  }
}
```

Every setting can be overridden by environment variables, e.g. `ConnectionStrings__Pleiades`, `Pleiades__DataDirectory`.

In a host integrating several data services, set `StopOnInitializationFailure` to `false`. A Pleiades failure (e.g. an invalid dump) is then logged and reported by its status and health check, and its endpoints return 503, without stopping the host.

### Startup, Seeding and Logs

Initialization runs in the background, so the host starts serving at once. Each step is logged with the `Pleiades:` prefix (category `Fusi.Api.DataServices.DataInitialization.Pleiades`), and the seeder logs the dump files, each table's rows and time:

```txt
[INF] Pleiades: initialization started (PostgreSQL host=db;database=pleiades;username=postgres;password=***; source: /var/pleiades)
[WRN] Pleiades: data store not reachable (attempt 1/10): ... Retrying in 3s...
[INF] Pleiades: checking data...
[INF] Pleiades: data not ready: database pleiades not found
[INF] Pleiades: seeding started
[INF] Creating database pleiades...
[INF] Found 24 dump files: ...
[INF] Importing table 3/23 place from 00004_place.bin (12.3 MB)...
[INF] Data import completed in 00:03:12.4: 41023 places
[INF] Pleiades: seeding completed in 00:03:15.0; data ready (places=41023)
```

### Status and Health

- `GET api/pleiades/status`: the Pleiades status.
- Health check `pleiades`: Healthy when ready; Degraded while initializing or seeding (HTTP 200 by default); Unhealthy when unavailable or failed (503).
- In code, inject `PleiadesStatus`, e.g. `await pleiadesStatus.WaitUntilReadyAsync(cancel)`.

### Docker

Use a PostGIS image for the database, and mount the dump directory:

```yml
services:
  pleiades-db:
    image: postgis/postgis
    environment:
      POSTGRES_PASSWORD: postgres
  my-api:
    image: my-api
    depends_on: [pleiades-db]
    environment:
      ConnectionStrings__Pleiades: "Host=pleiades-db;Username=postgres;Password=postgres;Database=pleiades"
      Pleiades__DataDirectory: "/var/pleiades"
    volumes:
      - ./dump:/var/pleiades:ro
```

## 6. The Standalone API

`PleiadesApi` uses `AddPleiadesServices`. It builds the data connection string from `ConnectionStrings:Default` and `DatabaseNames:Data`, and reads the data directory from `Data:SourceDir` (or `Pleiades:DataDirectory`). The initialization options are in its `Pleiades` section, where `StopOnInitializationFailure` is `false`. So, as in previous versions, a failed import is logged and the API keeps running (its data endpoints return 503), and the import is retried at the next start.

Before serving, the API seeds its accounts. This step creates the database with its schema if missing, and adds the stock users (`StockUsers`). It waits `SeedDelay` seconds first, if set, and retries on transient errors. The data import then runs in the background. The API maps `/health` for all its health checks.

## 7. Using Pleiades as a Library

```cs
IQuickSearch search = new PgSqlQuickSearch(
    "Host=localhost;Username=postgres;Password=postgres;Database=pleiades");
PlaceDetail? athens = await search.GetPlaceAsync("579885");

// seed a database from dumps
PleiadesSeeder seeder = new(connectionString, "/var/pleiades", logger);
if (!(await seeder.CheckAsync()).IsReady) await seeder.SeedAsync();
```

## 8. Working on the Solution

- **Build**: `dotnet build PleiadesApi.slnx`. In Debug, internal dependencies are project references. In Release, they are packages, so pack them in dependency order (`buildnpub.ps1` does it).
- **Test**: `dotnet test --solution PleiadesApi.slnx` (xUnit v3). `Pleiades.Ef.PgSql.Test` and the host test in `Pleiades.Api.Controllers.Test` need a local PostgreSQL server (user and password `postgres`), but not PostGIS: they create and drop their own `pleiades-test-*` databases.
- **Versioning**: the version of all the projects and of the internal packages is set only in [Directory.Build.props](Directory.Build.props) (`PleiadesVersion`). Package versions are managed centrally in [Directory.Packages.props](Directory.Packages.props).
- **Packages**: `.\buildnpub.ps1 -Pack` (add `-PushLocal` for the local feed, `-PushNuGet` for NuGet.org).

## 9. Upgrading from 4.0

- **Startup**: the data import runs in the background, after the API starts serving, rather than before. Data endpoints return 503 until the data are ready. `GET api/pleiades/status` and the `/health` endpoint are new. Connection failures of the data import are retried by the initialization service (`Pleiades:InitializationRetryCount` and `InitializationRetryDelaySeconds`). Account seeding before startup keeps its own retries and `SeedDelay`.
- **Projects**: the place and search controllers and their binding models moved to the new `Pleiades.Api.Controllers` package (namespaces `Pleiades.Api.Controllers` and `Pleiades.Api.Controllers.Models`). `BinaryDumpImporter` moved to `Pleiades.Ef.PgSql`.
- **Safety**: a database without the `place` table is recreated only if all its tables belong to Pleiades.
- **CLI**: new `import-dump` and `info` commands.
