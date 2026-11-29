using Fusi.Api.DataServices;
using Fusi.Api.DataServices.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;

namespace Pleiades.Api.Controllers;

/// <summary>
/// Pleiades data status, available also while the data are not ready.
/// </summary>
/// <param name="status">The Pleiades data status.</param>
[ApiController]
public sealed class PleiadesStatusController(PleiadesStatus status)
    : ControllerBase
{
    private readonly PleiadesStatus _status = status
        ?? throw new ArgumentNullException(nameof(status));

    /// <summary>
    /// Gets the status of the Pleiades data.
    /// </summary>
    /// <returns>Status.</returns>
    [HttpGet("api/pleiades/status")]
    [AllowWhenDataNotReady]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<DataServiceStatusModel> GetStatus() =>
        Ok(_status.GetSnapshot());
}
