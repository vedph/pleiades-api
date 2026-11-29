using Fusi.Api.DataServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Pleiades.Cli.Services;
using Pleiades.Ef.PgSql;
using Spectre.Console;
using Spectre.Console.Cli;
using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Pleiades.Cli.Commands;

/// <summary>
/// The outcome of a dump import.
/// </summary>
internal enum ImportDumpOutcome
{
    /// <summary>
    /// The data were already ready, and import was not forced.
    /// </summary>
    Skipped,

    /// <summary>
    /// The data were imported.
    /// </summary>
    Seeded,

    /// <summary>
    /// Import was not possible (e.g. no dump files).
    /// </summary>
    Unavailable
}

/// <summary>
/// Imports the binary table dumps (as written by the <c>export</c> command)
/// into a Pleiades database, creating it when missing. It uses the same
/// seeder used by the API on startup (<see cref="PleiadesSeeder"/>): the
/// import runs in a single transaction, and a database which already has
/// places is left untouched unless <c>--force</c> is specified.
/// </summary>
internal sealed class ImportDumpCommand : AsyncCommand<ImportDumpCommandSettings>
{
    /// <summary>
    /// Gets the connection string for the specified database, from the
    /// <c>Default</c> connection string template in configuration.
    /// </summary>
    /// <param name="database">The database name.</param>
    /// <returns>Connection string.</returns>
    /// <exception cref="InvalidOperationException">no template</exception>
    internal static string GetConnectionString(string database) =>
        string.Format(CultureInfo.InvariantCulture,
            CliAppContext.Configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException(
                "No connection string named 'Default' found"),
            database);

    /// <summary>
    /// Runs the import with the specified seeder.
    /// </summary>
    /// <param name="seeder">The seeder.</param>
    /// <param name="force">True to import even when the data are ready (the
    /// seeder must have been created with
    /// <see cref="PleiadesSeeder.ReplaceExisting"/> true).</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancel">The cancellation token.</param>
    /// <returns>The outcome, with the final readiness when available.
    /// </returns>
    /// <exception cref="InvalidOperationException">imported data not ready
    /// </exception>
    public static async Task<(ImportDumpOutcome Outcome,
        DataReadiness? Readiness)> RunAsync(IDataSeeder seeder, bool force,
        ILogger logger, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(seeder);
        ArgumentNullException.ThrowIfNull(logger);

        logger.LogInformation("Pleiades dump import into {Target}",
            seeder.Describe());

        string? unavailable = seeder.GetSeedingUnavailableReason();
        if (unavailable != null)
        {
            logger.LogError("Pleiades import not possible: {Reason}",
                unavailable);
            return (ImportDumpOutcome.Unavailable, null);
        }

        if (!force)
        {
            DataReadiness current = await seeder.CheckAsync(cancel);
            if (current.IsReady)
            {
                logger.LogInformation("Pleiades data already ready " +
                    "({Message}): import skipped", current.Message);
                return (ImportDumpOutcome.Skipped, current);
            }
            logger.LogInformation("Pleiades data not ready: {Message}",
                current.Message);
        }

        DataReadiness seeded = await seeder.SeedAsync(cancel);
        if (!seeded.IsReady)
        {
            throw new InvalidOperationException(
                "Pleiades import completed, but data are not ready: " +
                seeded.Message);
        }
        return (ImportDumpOutcome.Seeded, seeded);
    }

    /// <summary>
    /// Executes the command.
    /// </summary>
    public override async Task<int> ExecuteAsync(CommandContext context,
        ImportDumpCommandSettings settings, CancellationToken cancellationToken)
    {
        AnsiConsole.MarkupLine("[green underline]IMPORT DUMP[/]");
        AnsiConsole.MarkupLine(
            $"Source dir: [cyan]{Markup.Escape(settings.SourceDir)}[/]");
        AnsiConsole.MarkupLine($"Database: [cyan]{Markup.Escape(settings.DbName)}[/]");
        AnsiConsole.MarkupLine($"Force: [cyan]{settings.Force}[/]");

        PleiadesSeeder seeder = new(GetConnectionString(settings.DbName),
            settings.SourceDir, CliAppContext.Logger)
        {
            ReplaceExisting = settings.Force
        };

        (ImportDumpOutcome outcome, DataReadiness? readiness) = await RunAsync(
            seeder, settings.Force, CliAppContext.Logger, cancellationToken);

        switch (outcome)
        {
            case ImportDumpOutcome.Skipped:
                AnsiConsole.MarkupLine("[yellow]The database already has " +
                    "places: nothing imported. Use --force to reimport.[/]");
                return 0;
            case ImportDumpOutcome.Unavailable:
                AnsiConsole.MarkupLine("[red]Import not possible: " +
                    Markup.Escape(seeder.GetSeedingUnavailableReason() ?? "")
                    + "[/]");
                return 1;
            default:
                AnsiConsole.MarkupLine("[green]Import completed: " +
                    Markup.Escape(readiness?.Message ?? "") + "[/]");
                return 0;
        }
    }
}

/// <summary>
/// Settings for <see cref="ImportDumpCommand"/>.
/// </summary>
internal sealed class ImportDumpCommandSettings : CommandSettings
{
    /// <summary>
    /// The directory with the dump files.
    /// </summary>
    [CommandArgument(0, "<SOURCE_DIR>")]
    [Description("The directory with the binary dump files (NNNNN_table.bin)")]
    public string SourceDir { get; set; } = "";

    /// <summary>
    /// The database name.
    /// </summary>
    [CommandOption("-d|--db <NAME>")]
    [Description("The target database name")]
    [DefaultValue("pleiades")]
    public string DbName { get; set; } = "pleiades";

    /// <summary>
    /// True to import even when the database already has places.
    /// </summary>
    [CommandOption("-f|--force")]
    [Description("Import even when the database already has places (the " +
        "dumped tables are cleared before importing)")]
    [DefaultValue(false)]
    public bool Force { get; set; }

    /// <summary>
    /// Validates the settings.
    /// </summary>
    /// <returns>Result.</returns>
    public override ValidationResult Validate()
    {
        if (string.IsNullOrWhiteSpace(DbName))
            return ValidationResult.Error("Database name required");
        return Directory.Exists(SourceDir)
            ? ValidationResult.Success()
            : ValidationResult.Error($"Directory not found: {SourceDir}");
    }
}

/// <summary>
/// Settings for <see cref="InfoCommand"/>.
/// </summary>
internal sealed class InfoCommandSettings : CommandSettings
{
    /// <summary>
    /// The database name.
    /// </summary>
    [CommandOption("-d|--db <NAME>")]
    [Description("The database name")]
    [DefaultValue("pleiades")]
    public string DbName { get; set; } = "pleiades";
}

/// <summary>
/// Shows whether a Pleiades database is ready (i.e. it has places), without
/// changing it.
/// </summary>
internal sealed class InfoCommand : AsyncCommand<InfoCommandSettings>
{
    /// <summary>
    /// Executes the command.
    /// </summary>
    /// <returns>0 if ready, 3 if not.</returns>
    public override async Task<int> ExecuteAsync(CommandContext context,
        InfoCommandSettings settings, CancellationToken cancellationToken)
    {
        PleiadesSeeder seeder = new(
            ImportDumpCommand.GetConnectionString(settings.DbName), null);

        AnsiConsole.MarkupLine("[green underline]PLEIADES DATABASE INFO[/]");
        AnsiConsole.MarkupLine($"Store: [cyan]{Markup.Escape(seeder.Describe())}[/]");

        DataReadiness readiness = await seeder.CheckAsync(cancellationToken);
        AnsiConsole.MarkupLine(readiness.IsReady
            ? "State: [green]Ready[/]"
            : "State: [yellow]Not ready[/]");
        AnsiConsole.MarkupLine($"Message: {Markup.Escape(readiness.Message ?? "")}");

        return readiness.IsReady ? 0 : 3;
    }
}
