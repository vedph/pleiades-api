using Fusi.Api.DataServices;
using Microsoft.Extensions.Logging.Abstractions;
using Pleiades.Cli.Commands;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Pleiades.Cli.Test;

public sealed class ImportDumpCommandTest
{
    private sealed class FakeSeeder : IDataSeeder
    {
        public bool Ready { get; set; }
        public bool SeedResultReady { get; set; } = true;
        public string? Unavailable { get; set; }
        public int SeedCount { get; private set; }

        public string Describe() => "fake";

        public Task<DataReadiness> CheckAsync(CancellationToken cancel = default)
            => Task.FromResult(Ready
                ? DataReadiness.Ready("ok")
                : DataReadiness.NotReady("missing"));

        public string? GetSeedingUnavailableReason() => Unavailable;

        public Task<DataReadiness> SeedAsync(CancellationToken cancel = default)
        {
            SeedCount++;
            return Task.FromResult(SeedResultReady
                ? DataReadiness.Ready("seeded")
                : DataReadiness.NotReady("empty"));
        }
    }

    [Fact]
    public async Task RunAsync_NotReady_Seeds()
    {
        FakeSeeder seeder = new();

        (ImportDumpOutcome outcome, _) = await ImportDumpCommand.RunAsync(
            seeder, false, NullLogger.Instance,
            TestContext.Current.CancellationToken);

        Assert.Equal(ImportDumpOutcome.Seeded, outcome);
        Assert.Equal(1, seeder.SeedCount);
    }

    [Fact]
    public async Task RunAsync_Ready_Skipped()
    {
        FakeSeeder seeder = new() { Ready = true };

        (ImportDumpOutcome outcome, _) = await ImportDumpCommand.RunAsync(
            seeder, false, NullLogger.Instance,
            TestContext.Current.CancellationToken);

        Assert.Equal(ImportDumpOutcome.Skipped, outcome);
        Assert.Equal(0, seeder.SeedCount);
    }

    [Fact]
    public async Task RunAsync_ReadyForced_Seeds()
    {
        FakeSeeder seeder = new() { Ready = true };

        (ImportDumpOutcome outcome, _) = await ImportDumpCommand.RunAsync(
            seeder, true, NullLogger.Instance,
            TestContext.Current.CancellationToken);

        Assert.Equal(ImportDumpOutcome.Seeded, outcome);
    }

    [Fact]
    public async Task RunAsync_Unavailable_NotSeeded()
    {
        FakeSeeder seeder = new() { Unavailable = "no dumps" };

        (ImportDumpOutcome outcome, _) = await ImportDumpCommand.RunAsync(
            seeder, true, NullLogger.Instance,
            TestContext.Current.CancellationToken);

        Assert.Equal(ImportDumpOutcome.Unavailable, outcome);
        Assert.Equal(0, seeder.SeedCount);
    }

    [Fact]
    public async Task RunAsync_SeededNotReady_Throws()
    {
        FakeSeeder seeder = new() { SeedResultReady = false };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ImportDumpCommand.RunAsync(seeder, false, NullLogger.Instance,
                TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Settings_MissingDirectory_Invalid()
    {
        ImportDumpCommandSettings settings = new()
        {
            SourceDir = Path.Combine(Path.GetTempPath(),
                Guid.NewGuid().ToString("N"))
        };

        Assert.False(settings.Validate().Successful);
    }

    [Fact]
    public void Settings_ExistingDirectory_ValidWithDefaults()
    {
        ImportDumpCommandSettings settings = new()
        {
            SourceDir = Path.GetTempPath()
        };

        Assert.True(settings.Validate().Successful);
        Assert.Equal("pleiades", settings.DbName);
        Assert.False(settings.Force);
    }
}
