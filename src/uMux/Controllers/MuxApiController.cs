using Asp.Versioning;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using uMux.Enums;
using uMux.Services;

namespace uMux.Controllers;

[ApiVersion(Constants.Swagger.Version)]
[ApiExplorerSettings(GroupName = Constants.Swagger.GroupName)]
public class MuxApiController : MuxApiControllerBase
{
    private readonly IMuxService _muxService;

    public MuxApiController(IMuxService muxService) => _muxService = muxService;

    [HttpGet("status")]
    [ProducesResponseType<AssetStatus>(StatusCodes.Status200OK)]
    public Task<AssetStatus> GetStatus(string assetId) =>
        AssetStatuses.Get(_muxService, assetId, HttpContext?.RequestAborted ?? default);

    [HttpGet("sync/{jobId:guid}")]
    public IActionResult GetSync(Guid jobId, [FromServices] SyncStore store)
    {
        var result = store.Result(jobId);
        return result == null ? NoContent() : Ok(new
        {
            assetId = result.MuxAssetId,
            playbackUrl = result.PlaybackId,
            failed = result.Failed
        });
    }
}
