using Fusi.Api.DataServices;

namespace Pleiades.Api.Controllers;

/// <summary>
/// The status of the Pleiades data service, shared by its initialization
/// service, its controllers and its health check (named <c>pleiades</c>).
/// </summary>
public sealed class PleiadesStatus : DataServiceStatus
{
    /// <summary>
    /// The data service name.
    /// </summary>
    public const string NAME = "Pleiades";

    /// <summary>
    /// Initializes a new instance of the <see cref="PleiadesStatus"/> class.
    /// </summary>
    public PleiadesStatus() : base(NAME)
    {
    }
}
