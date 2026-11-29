using Fusi.Api.DataServices;
using Fusi.Api.DataServices.PgSql;
using Fusi.DbManager.PgSql;
using Npgsql;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Pleiades.Ef.PgSql.Test;

/// <summary>
/// Tests for <see cref="PleiadesSeeder"/>. These do not require PostGIS: the
/// databases are created by hand, rather than with the Pleiades schema.
/// </summary>
public sealed class PleiadesSeederTest : IDisposable
{
    private const string CS_TEMPLATE =
        "User ID=postgres;Password=postgres;Host=localhost;Port=5432;Database={0}";
    private const string DB_NAME = "pleiades-test-seed";

    private readonly PgSqlDbManager _dbManager = new(CS_TEMPLATE);
    private readonly string _dir;

    public PleiadesSeederTest()
    {
        RemoveDatabase();
        _dir = Path.Combine(Path.GetTempPath(), "pleiades-test-" +
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        RemoveDatabase();
        try { Directory.Delete(_dir, true); }
        catch (IOException) { /* best effort */ }
    }

    private static string ConnectionString => string.Format(CS_TEMPLATE, DB_NAME);

    private void RemoveDatabase()
    {
        NpgsqlConnection.ClearAllPools();
        if (_dbManager.Exists(DB_NAME)) _dbManager.RemoveDatabase(DB_NAME);
    }

    private void CreateDumpFile(string name = "00001_place.bin") =>
        File.WriteAllBytes(Path.Combine(_dir, name), [1, 2, 3]);

    private static async Task<long> CountAsync(string table)
    {
        await using NpgsqlConnection connection = new(ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using NpgsqlCommand cmd = new($"SELECT COUNT(*) FROM {table}",
            connection);
        return (long)(await cmd.ExecuteScalarAsync(
            TestContext.Current.CancellationToken))!;
    }

    [Fact]
    public void GetPleiadesTables_IncludesAllSchemas()
    {
        IReadOnlySet<string> tables = PleiadesSeeder.GetPleiadesTables();

        Assert.Contains("place", tables);
        Assert.Contains("name", tables);
        Assert.Contains("location", tables);
        Assert.Contains("connection_reference", tables);
        Assert.Contains("app_user", tables);
        Assert.Contains("app_user_token", tables);
        Assert.Contains("eix_token", tables);
        Assert.Contains("eix_occurrence", tables);
        Assert.Contains("__EFMigrationsHistory", tables);
        Assert.DoesNotContain("public", tables);
        // extension tables (PostGIS spatial_ref_sys) are not own tables, but
        // they are never considered foreign (see PgSqlDumpSeeder)
        Assert.DoesNotContain("spatial_ref_sys", tables);
    }

    [Fact]
    public async Task Check_Missing_NotReadyWithoutCreating()
    {
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        DataReadiness readiness = await seeder.CheckAsync(
            TestContext.Current.CancellationToken);

        Assert.False(readiness.IsReady);
        Assert.Contains("not found", readiness.Message);
        Assert.False(_dbManager.Exists(DB_NAME));
    }

    [Fact]
    public async Task Check_Places_Ready()
    {
        _dbManager.CreateDatabase(DB_NAME,
            "CREATE TABLE place (id VARCHAR(20)); " +
            "INSERT INTO place VALUES ('1'), ('2');", null);
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        DataReadiness readiness = await seeder.CheckAsync(
            TestContext.Current.CancellationToken);

        Assert.True(readiness.IsReady);
        Assert.Equal("2", readiness.Metadata!["places"]);
    }

    [Fact]
    public async Task Check_NoPlaces_NotReady()
    {
        _dbManager.CreateDatabase(DB_NAME, "CREATE TABLE place (id VARCHAR(20));",
            null);
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        DataReadiness readiness = await seeder.CheckAsync(
            TestContext.Current.CancellationToken);

        Assert.False(readiness.IsReady);
        Assert.Contains("no places", readiness.Message);
    }

    [Fact]
    public async Task ForeignDatabase_NeverChanged()
    {
        _dbManager.CreateDatabase(DB_NAME,
            "CREATE TABLE other (a INT); INSERT INTO other VALUES (1);", null);
        CreateDumpFile();
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        DataReadiness readiness = await seeder.CheckAsync(
            TestContext.Current.CancellationToken);
        Assert.False(readiness.IsReady);
        Assert.Contains("not a Pleiades database", readiness.Message);

        Assert.Throws<InvalidOperationException>(() => seeder.EnsureDatabase());
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => seeder.SeedAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, await CountAsync("other"));
    }

    private static long GetDatabaseOid()
    {
        using NpgsqlConnection connection = new(
            string.Format(CS_TEMPLATE, "postgres"));
        connection.Open();
        using NpgsqlCommand cmd = new(
            "SELECT oid FROM pg_database WHERE datname=$1", connection);
        cmd.Parameters.Add(new() { Value = DB_NAME });
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    [Fact]
    public void EnsureDatabase_EmptyDatabase_IsNotDropped()
    {
        // e.g. created by the PostgreSQL container from POSTGRES_DB
        _dbManager.CreateDatabase(DB_NAME, "SELECT 1;", null);
        long oid = GetDatabaseOid();
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        // without PostGIS (as in these tests) the schema cannot be created,
        // but the database must be the same: it gets the schema in place
        try
        {
            seeder.EnsureDatabase();
        }
        catch (PostgresException)
        {
            // PostGIS not available
        }

        Assert.True(_dbManager.Exists(DB_NAME));
        Assert.Equal(oid, GetDatabaseOid());
    }

    [Fact]
    public async Task SeedAsync_PlacesExist_SkipsImport()
    {
        // the dump file is not valid: importing it would fail
        _dbManager.CreateDatabase(DB_NAME,
            "CREATE EXTENSION IF NOT EXISTS pg_trgm; " +
            "CREATE TABLE place (id VARCHAR(20)); " +
            "INSERT INTO place VALUES ('1');", null);
        CreateDumpFile();
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        DataReadiness readiness = await seeder.SeedAsync(
            TestContext.Current.CancellationToken);

        Assert.True(readiness.IsReady);
        Assert.Equal(1, await CountAsync("place"));
    }

    [Fact]
    public async Task SeedAsync_NoDumps_Throws()
    {
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => seeder.SeedAsync(TestContext.Current.CancellationToken));
        Assert.False(_dbManager.Exists(DB_NAME));
    }

    [Fact]
    public void Unavailable_NoDirectory()
    {
        PleiadesSeeder seeder = new(ConnectionString, null);

        Assert.Contains("not configured", seeder.GetSeedingUnavailableReason());
    }

    [Fact]
    public void Unavailable_MissingDirectory()
    {
        PleiadesSeeder seeder = new(ConnectionString,
            Path.Combine(_dir, "missing"));

        Assert.Contains("not found", seeder.GetSeedingUnavailableReason());
    }

    [Fact]
    public void Unavailable_NoDumpFiles_ListsEntries()
    {
        File.WriteAllText(Path.Combine(_dir, "readme.txt"), "x");
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        string? reason = seeder.GetSeedingUnavailableReason();

        Assert.Contains("no dump files", reason);
        Assert.Contains("readme.txt", reason);
    }

    [Fact]
    public void Available_WithDumpFiles()
    {
        CreateDumpFile();
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        Assert.Null(seeder.GetSeedingUnavailableReason());
    }

    [Fact]
    public void GetDumpFiles_SortedByOrdinal()
    {
        CreateDumpFile("00002_name.bin");
        CreateDumpFile("00001_place.bin");
        CreateDumpFile("place.bin");
        File.WriteAllText(Path.Combine(_dir, "00003_x.txt"), "");
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        IList<BinaryDumpFile> files = seeder.GetDumpFiles()!;

        Assert.Equal(["place", "name"], files.Select(f => f.Table));
        Assert.Equal(3, files[0].Length);
    }

    [Fact]
    public void QuoteTable_QuotesParts()
    {
        Assert.Equal("\"public\".\"place\"",
            BinaryDumpImporter.QuoteTable("public.place"));
        Assert.Equal("\"a\"\"b\"", BinaryDumpImporter.QuoteTable("a\"b"));
    }

    [Fact]
    public void Describe_NoPassword()
    {
        PleiadesSeeder seeder = new(ConnectionString, _dir);

        string description = seeder.Describe();

        Assert.DoesNotContain("Password=postgres", description);
        Assert.Contains(_dir, description);
    }

    [Fact]
    public async Task UnreachableServer_TransientError()
    {
        PleiadesSeeder seeder = new("User ID=postgres;Password=postgres;" +
            "Host=localhost;Port=1;Database=pl-none;Timeout=2", _dir);

        Exception error = await Assert.ThrowsAnyAsync<Exception>(
            () => seeder.CheckAsync(TestContext.Current.CancellationToken));

        Assert.True(((IDataSeeder)seeder).IsTransient(error));
    }

    [Fact]
    public void Constructor_NoDatabaseName_Throws()
    {
        Assert.Throws<ArgumentException>(() => new PleiadesSeeder(
            "User ID=postgres;Password=postgres;Host=localhost", _dir));
    }
}
