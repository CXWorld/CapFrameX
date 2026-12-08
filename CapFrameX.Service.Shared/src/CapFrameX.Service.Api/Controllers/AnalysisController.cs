using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Analysis;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// What the analysis can do, independent of any one record.
/// </summary>
/// <remarks>
/// The analysis of a record is served under the record (<c>/api/records/{id}/analysis</c>); this is
/// for what a view needs before it asks one - which metrics a tile may show.
/// </remarks>
[ApiController]
[Route("api/analysis")]
public sealed class AnalysisController : ControllerBase
{
    /// <summary>Lists the metrics the service computes, in the order a picker shows them.</summary>
    /// <remarks>
    /// Exactly the ones an analysis request accepts: a metric offered here and refused there would
    /// be a tile that never fills.
    /// </remarks>
    [HttpGet("metrics")]
    public ActionResult<IReadOnlyList<MetricInfoDto>> Metrics() => Ok(MetricCatalog.Describe());
}
