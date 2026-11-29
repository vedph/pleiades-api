using Fusi.Api.DataServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Pleiades.Ef.PgSql;
using Pleiades.Search;
using Pleiades.Search.PgSql;
using System;
using System.Linq;

namespace Pleiades.Api.Controllers;

/// <summary>
/// Extension methods for adding the Pleiades API to an ASP.NET Core
/// application.
/// </summary>
public static class PleiadesServiceExtensions
{
    /// <summary>
    /// The name of the configuration section with Pleiades options, and of
    /// the Pleiades connection string (<c>ConnectionStrings:Pleiades</c>).
    /// </summary>
    public const string SECTION_NAME = "Pleiades";

    /// <summary>
    /// Adds the Pleiades services and controllers: the search service
    /// (<see cref="IQuickSearch"/>, a stateless thread-safe singleton), the
    /// seeder (<see cref="PleiadesSeeder"/>), the status
    /// (<see cref="PleiadesStatus"/>), the health check (<c>pleiades</c>), the
    /// place and search controllers, and, unless disabled, the background
    /// service which creates the database when missing, and imports the
    /// binary dumps from the data directory when it has no places. The host
    /// starts serving at once; Pleiades endpoints return 503 until the data
    /// are ready. Calling this method more than once has no further effect.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="configure">The options configuration.</param>
    /// <returns>The services, for chaining.</returns>
    /// <exception cref="ArgumentNullException">services or configure
    /// </exception>
    /// <exception cref="InvalidOperationException">invalid options</exception>
    public static IServiceCollection AddPleiadesServices(
        this IServiceCollection services,
        Action<PleiadesServicesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        PleiadesServicesOptions options = new();
        configure(options);
        options.Validate();

        // idempotent
        if (services.Any(d => d.ServiceType == typeof(PleiadesStatus)))
            return services;

        services.TryAddSingleton(options);

        // search: stateless and thread-safe (each call uses its own pooled
        // connection), so it is a singleton
        services.TryAddSingleton<IQuickSearch>(_ =>
            new PgSqlQuickSearch(options.ConnectionString!));

        // seeder, status, health check, initialization
        services.AddDataService<PleiadesStatus, PleiadesSeeder>(options,
            sp => new PleiadesSeeder(options.ConnectionString!,
                options.DataDirectory,
                sp.GetRequiredService<ILoggerFactory>()
                  .CreateLogger<PleiadesSeeder>()));

        // controllers from this assembly
        services.AddControllers()
            .AddApplicationPart(typeof(PlaceController).Assembly);

        return services;
    }

    /// <summary>
    /// Adds the Pleiades services and controllers, reading options from the
    /// <c>Pleiades</c> configuration section, and the connection string from
    /// <c>ConnectionStrings:Pleiades</c> when the section has no
    /// <c>ConnectionString</c>. See <see cref="AddPleiadesServices(
    /// IServiceCollection, Action{PleiadesServicesOptions})"/>.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="configuration">The configuration root.</param>
    /// <param name="configure">Optional action to further configure options
    /// after binding them.</param>
    /// <returns>The services, for chaining.</returns>
    /// <exception cref="ArgumentNullException">services or configuration
    /// </exception>
    public static IServiceCollection AddPleiadesServices(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<PleiadesServicesOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        return services.AddPleiadesServices(options =>
        {
            configuration.GetSection(SECTION_NAME).Bind(options);
            if (string.IsNullOrWhiteSpace(options.ConnectionString))
            {
                options.ConnectionString =
                    configuration.GetConnectionString(SECTION_NAME);
            }
            if (string.IsNullOrWhiteSpace(options.DataDirectory))
                options.DataDirectory = null;
            configure?.Invoke(options);
        });
    }
}
