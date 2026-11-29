using Fusi.Api.DataServices;
using Fusi.Api.DataServices.Mvc;
using Fusi.DbManager.PgSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Pleiades.Ef.PgSql;
using Pleiades.Search;
using Pleiades.Search.PgSql;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Pleiades.Api.Controllers.Test;

public sealed class PleiadesServiceExtensionsTest
{
    private const string CS =
        "Host=localhost;Username=postgres;Password=secret;Database=pleiades";

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private static ServiceCollection CreateServices()
    {
        ServiceCollection services = new();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<IHostApplicationLifetime, FakeLifetime>();
        return services;
    }

    private static int CountInitServices(IServiceProvider provider) =>
        provider.GetServices<IHostedService>().Count(s =>
            s is DataInitializationService<PleiadesStatus, PleiadesSeeder>);

    [Fact]
    public void AddPleiadesServices_RegistersAll()
    {
        ServiceCollection services = CreateServices();

        services.AddPleiadesServices(o =>
        {
            o.ConnectionString = CS;
            o.DataDirectory = "/var/pleiades";
        });

        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.IsType<PgSqlQuickSearch>(provider.GetRequiredService<IQuickSearch>());
        PleiadesStatus status = provider.GetRequiredService<PleiadesStatus>();
        Assert.Equal(DataServiceState.Initializing, status.State);
        Assert.Same(status, provider.GetRequiredService<DataServiceStatus>());
        Assert.Equal(1, CountInitServices(provider));
        string description = provider.GetRequiredService<PleiadesSeeder>()
            .Describe();
        Assert.DoesNotContain("secret", description);
        Assert.Contains("/var/pleiades", description);

        HealthCheckRegistration health = Assert.Single(provider
            .GetRequiredService<IOptions<HealthCheckServiceOptions>>()
            .Value.Registrations);
        Assert.Equal("pleiades", health.Name);
    }

    [Fact]
    public void AddPleiadesServices_NoConnectionString_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            CreateServices().AddPleiadesServices(_ => { }));
    }

    [Fact]
    public void AddPleiadesServices_AutoInitDisabled_Ready()
    {
        ServiceCollection services = CreateServices();

        services.AddPleiadesServices(o =>
        {
            o.ConnectionString = CS;
            o.EnableAutoInitialization = false;
        });

        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Equal(0, CountInitServices(provider));
        Assert.True(provider.GetRequiredService<PleiadesStatus>().IsReady);
    }

    [Fact]
    public void AddPleiadesServices_Twice_RegistersOnce()
    {
        ServiceCollection services = CreateServices();

        services.AddPleiadesServices(o => o.ConnectionString = CS);
        services.AddPleiadesServices(o => o.ConnectionString = CS);

        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Equal(1, CountInitServices(provider));
        Assert.Single(provider.GetServices<IQuickSearch>());
    }

    [Fact]
    public void AddPleiadesServices_Configuration_Bound()
    {
        ServiceCollection services = CreateServices();
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Pleiades"] = CS,
                ["Pleiades:DataDirectory"] = "/data/dump",
                ["Pleiades:InitializationRetryCount"] = "6",
                ["Pleiades:StopOnInitializationFailure"] = "false"
            }).Build();

        services.AddPleiadesServices(config);

        using ServiceProvider provider = services.BuildServiceProvider();
        PleiadesServicesOptions options =
            provider.GetRequiredService<PleiadesServicesOptions>();
        Assert.Equal(CS, options.ConnectionString);
        Assert.Equal("/data/dump", options.DataDirectory);
        Assert.Equal(6, options.InitializationRetryCount);
        Assert.False(options.StopOnInitializationFailure);
    }

    [Fact]
    public void AddPleiadesServices_Configuration_BlankDataDirectoryNull()
    {
        ServiceCollection services = CreateServices();
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Pleiades"] = CS,
                ["Pleiades:DataDirectory"] = ""
            }).Build();

        services.AddPleiadesServices(config);

        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Null(provider.GetRequiredService<PleiadesServicesOptions>()
            .DataDirectory);
    }

    [Theory]
    [InlineData(typeof(PlaceController))]
    [InlineData(typeof(QuickSearchController))]
    public void DataControllers_RequireDataReady(Type type)
    {
        Assert.NotNull(type.GetCustomAttribute<
            RequireDataReadyAttribute<PleiadesStatus>>());
    }

    [Fact]
    public void StatusController_AllowedWhenNotReady()
    {
        Assert.NotNull(typeof(PleiadesStatusController)
            .GetMethod(nameof(PleiadesStatusController.GetStatus))!
            .GetCustomAttribute<AllowWhenDataNotReadyAttribute>());
    }
}

/// <summary>
/// End-to-end tests running a real host with Pleiades services. They do
/// not require PostGIS, as no database is created.
/// </summary>
public sealed class PleiadesApiHostTest : IDisposable
{
    private const string CS_TEMPLATE =
        "User ID=postgres;Password=postgres;Host=localhost;Port=5432;Database={0}";
    private const string DB_NAME = "pleiades-test-host";

    private readonly PgSqlDbManager _dbManager = new(CS_TEMPLATE);

    public PleiadesApiHostTest()
    {
        RemoveDatabase();
    }

    public void Dispose() => RemoveDatabase();

    private void RemoveDatabase()
    {
        NpgsqlConnection.ClearAllPools();
        if (_dbManager.Exists(DB_NAME)) _dbManager.RemoveDatabase(DB_NAME);
    }

    [Fact]
    public async Task NoDumps_Unavailable503AndStatus()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddPleiadesServices(o =>
        {
            o.ConnectionString = string.Format(CS_TEMPLATE, DB_NAME);
            o.DataDirectory = null;
        });
        await using WebApplication app = builder.Build();
        app.MapControllers();
        app.MapHealthChecks("/health");
        await app.StartAsync(TestContext.Current.CancellationToken);

        await app.Services.GetRequiredService<PleiadesStatus>()
            .WaitForSettledAsync(TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30),
                TestContext.Current.CancellationToken);
        using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };

        HttpResponseMessage lookup = await client.GetAsync("api/lookup",
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, lookup.StatusCode);
        HttpResponseMessage place = await client.GetAsync("api/places/579885",
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, place.StatusCode);

        HttpResponseMessage status = await client.GetAsync(
            "api/pleiades/status", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(
            await status.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken));
        Assert.Equal("Unavailable", doc.RootElement.GetProperty("state").GetString());
        Assert.Contains("not configured",
            doc.RootElement.GetProperty("message").GetString());

        HttpResponseMessage health = await client.GetAsync("health",
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, health.StatusCode);

        // nothing was created
        Assert.False(_dbManager.Exists(DB_NAME));

        await app.StopAsync(TestContext.Current.CancellationToken);
    }
}
