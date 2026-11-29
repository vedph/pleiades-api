using Embix.PgSql;
using Fusi.Api.DataServices.PgSql;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;

namespace Pleiades.Ef.PgSql;

/// <summary>
/// The Pleiades data seeder, shared by the API (for its startup
/// initialization) and by the CLI tool (see <see cref="PgSqlDumpSeeder"/>).
/// The data are imported from the binary table dumps
/// (<c>NNNNN_table.bin</c>, as written by <c>pleitool export</c>) found in
/// a directory, in a single transaction, so that a failed import leaves no
/// partial data. The data are ready when the database has places, so that
/// the dumps are required to seed.
/// </summary>
public sealed class PleiadesSeeder : PgSqlDumpSeeder
{
    // tables created by EF, besides those in the schemas
    private static readonly string[] _extraTables = ["__EFMigrationsHistory"];

    private static readonly Lazy<IReadOnlySet<string>> _pleiadesTables =
        new(() => new PleiadesSeeder("Host=localhost;Database=pleiades", null)
            .GetOwnTables());

    /// <summary>
    /// Initializes a new instance of the <see cref="PleiadesSeeder"/> class.
    /// </summary>
    /// <param name="connectionString">The connection string to the target
    /// database, including its name.</param>
    /// <param name="dataDirectory">The directory with the binary dump files,
    /// or null if not available.</param>
    /// <param name="logger">The optional logger.</param>
    /// <exception cref="ArgumentNullException">connectionString</exception>
    /// <exception cref="ArgumentException">no database name</exception>
    public PleiadesSeeder(string connectionString, string? dataDirectory,
        ILogger? logger = null) : base(connectionString, dataDirectory, logger)
    {
    }

    /// <summary>
    /// The service name.
    /// </summary>
    protected override string ServiceName => "Pleiades";

    /// <summary>
    /// The main table.
    /// </summary>
    protected override string MainTable => "place";

    /// <summary>
    /// The name of the data items.
    /// </summary>
    protected override string DataName => "places";

    /// <summary>
    /// A database without places is not ready: the dumps are required.
    /// </summary>
    protected override bool IsEmptyReady => false;

    /// <summary>
    /// Gets the database schema (data and accounts). The text index tables
    /// are created by <see cref="OnDatabaseEnsured"/>.
    /// </summary>
    /// <returns>SQL.</returns>
    protected override string GetSchema() => PleiadesDbSchema.Get();

    /// <summary>
    /// Gets the text index tables, and the EF tables.
    /// </summary>
    /// <returns>Table names.</returns>
    protected override IEnumerable<string> GetExtraTables() =>
        [.. ParseTableNames(PgSqlPleiadesTableInitializer.GetSchemaSql()),
         .. _extraTables];

    /// <summary>
    /// Gets the names of the tables belonging to a Pleiades database, as
    /// defined by its schemas (data, accounts, text index).
    /// </summary>
    /// <returns>Names (case-insensitive set).</returns>
    public static IReadOnlySet<string> GetPleiadesTables() =>
        _pleiadesTables.Value;

    /// <summary>
    /// Ensures the text index (Embix) tables (idempotent).
    /// </summary>
    /// <param name="created">True if the database was just created.</param>
    protected override void OnDatabaseEnsured(bool created)
    {
        Logger.LogInformation("Ensuring text index tables...");
        new PgSqlPleiadesTableInitializer(
            new PgSqlDbConnectionFactory(ConnectionString)).Initialize(false);
    }

    /// <summary>
    /// Imports the dumps, dropping the text index secondary indexes before
    /// importing and recreating them after it, which is much faster.
    /// </summary>
    /// <param name="files">The files.</param>
    /// <param name="cancel">The cancellation token.</param>
    protected override void ImportDumps(IList<BinaryDumpFile> files,
        CancellationToken cancel)
    {
        PgSqlPleiadesTableInitializer indexInitializer =
            new(new PgSqlDbConnectionFactory(ConnectionString));

        Logger.LogInformation("Dropping text index secondary indexes...");
        indexInitializer.DropIndexes();

        bool imported = false;
        try
        {
            base.ImportDumps(files, cancel);
            imported = true;
        }
        finally
        {
            Logger.LogInformation("Creating text index secondary indexes...");
            try
            {
                indexInitializer.CreateIndexes();
            }
            catch (Exception ex) when (!imported)
            {
                // do not hide the import error
                Logger.LogError(ex, "Error creating text index secondary " +
                    "indexes: {Message}", ex.Message);
            }
        }
    }
}
