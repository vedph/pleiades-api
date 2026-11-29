# History

## 4.2.0

- 2026-11-29: `PleiadesSeeder` now derives from `PgSqlDumpSeeder` (new package `Fusi.Api.DataServices.PgSql` 0.2.0), the base seeder shared with the other data services seeded from binary dumps (Pythia, Thll, LSJ):
  - fix: an existing empty database (e.g. created by the PostgreSQL container from `POSTGRES_DB`, possibly with just the PostGIS tables) now gets the schema in place, rather than being dropped and recreated, which lost its owner and grants.
  - safety: a database without the `place` table and with only Pleiades tables is recreated only when all its tables are empty; otherwise, it is never dropped.
  - ⚠️ `BinaryDumpImporter` and `BinaryDumpFile` moved from `Pleiades.Ef.PgSql` to `Fusi.Api.DataServices.PgSql` (namespace `Fusi.Api.DataServices.PgSql`).

## 4.1.0

- 2026-11-29: aligned to the shared data service architecture (`Fusi.Api.DataServices`), so that the Pleiades services can be integrated into other APIs:
  - new package `Pleiades.Api.Controllers`, with the place and search controllers and their binding models (moved from `PleiadesApi`: namespaces `Pleiades.Api.Controllers` and `Pleiades.Api.Controllers.Models`), `PleiadesStatus`, the new `GET api/pleiades/status` endpoint, and `AddPleiadesServices` (also `AddPleiadesServices(IConfiguration)`, binding the `Pleiades` section and `ConnectionStrings:Pleiades`). It registers `IQuickSearch`, the seeder, the status, the `pleiades` health check, the controllers, and the background initialization service; it validates options and is idempotent.
  - new `PleiadesSeeder` in `Pleiades.Ef.PgSql`, shared by the API and the CLI, with the database creation and dump import logic formerly in `AppDatabaseInitializer`. `BinaryDumpImporter` moved from `PleiadesApi` to `Pleiades.Ef.PgSql`.
  - ⚠️ API startup: the data import runs in the background after the API starts serving, rather than before it. Data endpoints return 503 (problem details, with `Retry-After` while initializing or seeding) until the database has places. Account seeding (database creation and stock users) still runs before serving, with `SeedDelay` and its retries. The initialization options are in the new `Pleiades` section; there, `StopOnInitializationFailure` is false, so that, as before, a failed import is logged and the API keeps running without data.
  - **safety**: a database without the `place` table is recreated only if all its tables belong to Pleiades (as defined by its schemas). A database which also contains other tables, e.g. because of a wrong connection string, is never changed, and seeding fails with an explicit message. Before, it was dropped.
  - `PleiadesApi`: `/health` endpoint.
  - CLI: new `import-dump` command (import binary dumps with the API's seeder; `--force` to reimport) and `info` command.
  - new `DEVELOPER.md`.
  - new test projects (xUnit v3): `Pleiades.Ef.PgSql.Test`, `Pleiades.Api.Controllers.Test`, `pleitool.Test`.

## 4.0.0

- 2026-11-14: ⚠️ upgraded to .NET 11. Note that Entity Framework Core related packages are not yet updated as we wait for the PostgreSQL provider to be released.

## 3.0.2

- 2026-10-31: API database initialization:
  - data are imported from binary table dumps (`NNNNN_table.bin`) in `Data:SourceDir` (default `/var/pleiades`) whenever the database has no places, not only when it is created, in a single transaction, so that a failed import leaves no partial data and is retried at the next start. Import errors are logged without stopping the API. PostGIS `spatial_ref_sys` is skipped (it is populated by the extension, so importing it failed on duplicate keys), non-empty target tables (like seeded accounts) are cleared before importing, the text index secondary indexes are rebuilt once at the end, and sequences are synchronized with the imported IDs.
  - a database left without tables by a failed creation is recreated.
  - connection strings without the `{0}` database placeholder (e.g. `...;Database=pleiades`) are accepted; `ConnectionStrings:Auth` defaults to `Default`, so that overriding `Default` alone (e.g. in Docker) is enough.
  - log: the console sink is enabled unless `Auditing:Console` is `false` (before, the API logged nothing to `docker logs` after startup); detailed seeding log (configuration, dump files, per-table rows and times); EF commands are logged only from warning level.
  - only transient database errors are retried, with more attempts.
  - CLI: `pop-spatial` repairs polygons with unclosed rings from GeoJSON, which could not be restored from a binary dump.
- 2026-10-30:
  - search: the bounding box can cross the antimeridian (its SW corner longitude is then greater than the NE one, as in GeoJSON), rather than being rejected. Added a polygonal `region` filter (`region`, `containedInRegion`), whose longitudes can exceed 180 to cross the antimeridian; regions are made valid, and both boxes and regions are split at the antimeridian with `ST_WrapX` when needed. Region parsing and validation are in `SpatialRegion`.
  - search: equality tokens (`=` or no operator) which are stopwords or digits only are dropped, like when indexing. Before, any text including e.g. `of` or `the` (like a full place title) matched nothing when all the tokens were required.
  - README: documented stopwords in the text syntax; fixed the temples example, as Pleiades has both `temple` and `temple-2` place types.
  - unified versions.
  - updated Docker compose.

## 3.0.0

- 2026-10-29:
  - API: string values missing in the data (often empty strings in the source) are returned as `null`; the place bounding box property is `bbox`.
  - index: the rank is reduced for entities whose review state is not `published` (rather than only `pending`, which is no longer used by Pleiades).
  - CLI: the log level is set by `LogLevel` in `appsettings.json` (default `Information`, also in debug builds, where the indexer logged each token); fixed old logs not deleted in debug builds; the interactive `query` command no longer loops forever without a console.
  - README: added the full API reference.
- 2026-10-29: revision for Embix 5 and Fusi.Api.Auth 7.1 (breaking changes):
  - **Embix 5**: SqlKata dropped. The index builder factory writes via `PgSqlIndexWriter` (`COPY`); the metadata supplier takes an `IDbConnectionFactory`; the CLI `index` command drops secondary indexes before the bulk load and recreates them at its end. The profile data queries no longer page records, and location years are indexed too (unknown 0-0 years as NULL). ⚠️ Rebuild the index with `pleitool index ... -c`.
  - **search**: rewritten with parameterized SQL (`QuickSearchBuilder` takes a `SqlDialect` and returns a `PagedSqlQuery`); `IQuickSearch` is async, and adds `GetPlaceAsync` and `GetNearbyAsync`. Fixed: invalid SQL from mismatched subquery aliases; duplicate results for places with more than one type, and places without type excluded; type and spatial filters repeated for each token rather than applied once; tokens empty after filtering matching any place; BC years ignored (`YearMin`/`YearMax` filters were applied only when positive); year filter now matches overlapping ranges; distances computed without index (now `ST_DWithin` on geography); the bounding box was built by string concatenation and `IsBBoxContainer` was ignored (now `ST_Intersects`/`ST_Covers` on the place's bounding box); unlocated places returned 0,0 coordinates (now null). Added: multiple place types, sort by distance (KNN), distance in results.
  - **schema and performance**: added indexes on all the foreign keys, `place_meta`, `place.title`, GiST indexes on `place.geo_pt`, `place.geo_bbx::geometry`, `location.geo`; Pleiades index tables with a covering occurrence index including rank and years, and trigram/pattern token indexes. Only the `postgis` and `pg_trgm` extensions are created (raster, topology and sfcgal were unused). `pleitool pop-spatial` adds missing indexes to existing databases.
  - **import**: fixed `place_attestations` table name; links (`connectsWith` and connections) to places read before the source place were never resolved, and every other target URI was skipped; duplicate place links; `E` import flag meaning connections rather than creators; EF change tracker growing with the whole import. `pop-spatial` no longer maps unlocated places to 0,0, and can be rerun.
  - **API**: auth aligned with Fusi.Api.Auth 7.1 (`AddJwtBearerAuthentication`, Identity lockout and unique email, async seeding retry, secrets masked in environment dump); added the auth, account and user controllers; added `api/places/{id}` and `api/places/{id}/nearby`. Fixed: search connection string read from a missing setting; database created twice at first start, with a broken index script; paging defaults failing validation; rate limiter applied before authentication and sending an email for each rejected request; exception handler pointing to a missing `/Error` page. Added validation of search parameters, response caching, problem details, and XML documentation for OpenAPI.
- 2026-10-29: upgraded to NET 10.
- 2025-02-04: updated packages and auth code.

## 2.0.0

- 2024-11-30: ⚠️ upgraded to NET 9.

## 1.0.0

- 2024-06-13: upgraded to NET 8.
- 2023-01-12:
  - upgraded to NET 7.
  - refactored CLI to use [Spectre Console](https://spectreconsole.net)
  - updated packages.
- 2022-09-18: updated packages.
- 2021-11-09: upgraded to NET 6.
