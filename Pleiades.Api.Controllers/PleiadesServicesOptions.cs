using Fusi.Api.DataServices;
using System;

namespace Pleiades.Api.Controllers;

/// <summary>
/// Configuration options for Pleiades services. The initialization options
/// (<c>EnableAutoInitialization</c>, <c>InitializationDelaySeconds</c>,
/// <c>InitializationRetryCount</c>, <c>InitializationRetryDelaySeconds</c>,
/// <c>StopOnInitializationFailure</c>) are inherited from
/// <see cref="DataInitializationOptions"/>.
/// </summary>
public class PleiadesServicesOptions : DataInitializationOptions
{
    /// <summary>
    /// The PostgreSQL (with PostGIS) connection string, including the
    /// database name (e.g. <c>Host=localhost;Username=postgres;
    /// Password=postgres;Database=pleiades</c>). Required.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// The directory with the binary table dumps (<c>NNNNN_table.bin</c>,
    /// as written by <c>pleitool export</c>) to import when the database has
    /// no places. When null or without dump files, no import occurs.
    /// </summary>
    public string? DataDirectory { get; set; }

    /// <summary>
    /// Validates these options.
    /// </summary>
    /// <exception cref="InvalidOperationException">invalid options</exception>
    public override void Validate()
    {
        base.Validate();
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            throw new InvalidOperationException(
                "Pleiades services require a connection string " +
                "(PleiadesServicesOptions.ConnectionString, or " +
                "ConnectionStrings:Pleiades in configuration)");
        }
    }
}
