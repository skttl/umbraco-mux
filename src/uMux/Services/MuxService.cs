using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using Mux.Csharp.Sdk.Api;
using Mux.Csharp.Sdk.Model;
using uMux.Configuration;

namespace uMux.Services;

public class MuxService : IMuxService
{
    private readonly MuxSettings _settings;
    private readonly AssetsApi _assetsApi;
    private readonly DirectUploadsApi _directUploadsApi;
    private readonly IHttpClientFactory _httpClientFactory;

    public MuxService(IOptionsMonitor<MuxSettings> options, IHttpClientFactory httpClientFactory)
    {
        _settings = options.CurrentValue;

        var config = GetConfiguration();
        _assetsApi = new AssetsApi(config);
        _directUploadsApi = new DirectUploadsApi(config);
        _httpClientFactory = httpClientFactory;
    }

    private Mux.Csharp.Sdk.Client.Configuration GetConfiguration()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(_settings.ApiBasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(_settings.ApiTokenId);
        ArgumentException.ThrowIfNullOrWhiteSpace(_settings.ApiSecret);

        return new Mux.Csharp.Sdk.Client.Configuration()
        {
            BasePath = _settings.ApiBasePath,
            Username = _settings.ApiTokenId,
            Password = _settings.ApiSecret,
        };
    }

    public async Task<AssetResponse> GetAsset(
        string assetId,
        CancellationToken cancellationToken = default
    )
    {
        return await _assetsApi.GetAssetAsync(assetId, cancellationToken);
    }

    public async Task<AssetResponse> CreateAsset(
        byte[] bytes,
        string? title = null,
        string? creatorId = null,
        string? externalId = null,
        CancellationToken cancellationToken = default
    )
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var asset = await Upload(stream, bytes.Length, title, creatorId, externalId, cancellationToken);
        return await GetAsset(asset.Data.Id, cancellationToken);
    }

    internal async Task<AssetResponse> Upload(Stream stream, long length, string? title, string? creatorId,
        string? externalId, CancellationToken cancellationToken)
    {
        var createRequest = new CreateUploadRequest
        {
            Test = _settings.TestModeEnabled,
            NewAssetSettings = new CreateAssetRequest(
                playbackPolicies: new List<PlaybackPolicy> { _settings.PlaybackPolicy },
                videoQuality: _settings.VideoQuality switch
                {
                    VideoQuality.Basic => CreateAssetRequest.VideoQualityEnum.Basic,
                    VideoQuality.Premium => CreateAssetRequest.VideoQualityEnum.Premium,
                    VideoQuality.Plus => CreateAssetRequest.VideoQualityEnum.Plus,
                    _ => CreateAssetRequest.VideoQualityEnum.Basic,
                },
                test: _settings.TestModeEnabled,
                meta: new AssetMetadata(title, creatorId, externalId)
            ),
        };

        var response = await _directUploadsApi.CreateDirectUploadAsync(createRequest, cancellationToken);

        // put request to url with content type application/octet-stream
        using var client = _httpClientFactory.CreateClient(nameof(MuxService));
        client.Timeout = TimeSpan.FromMinutes(30);
        using var content = new StreamContent(stream);
        content.Headers.ContentLength = length;
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var put = await client.PutAsync(response.Data.Url, content, cancellationToken);
        put.EnsureSuccessStatusCode();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var upload = await _directUploadsApi.GetDirectUploadAsync(response.Data.Id, cancellationToken);
            if (!string.IsNullOrEmpty(upload.Data.AssetId))
                return new AssetResponse(new Asset(id: upload.Data.AssetId));
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }
        throw new TimeoutException("Mux did not assign an asset ID in time.");
    }

    public async Task<AssetResponse> CopyAsset(
        string assetId,
        string? title = null,
        string? creatorId = null,
        string? externalId = null,
        CancellationToken cancellationToken = default
    )
    {
        var asset = await GetAsset(assetId, cancellationToken);
        ArgumentNullException.ThrowIfNull(asset, nameof(asset));

        var createRequest = new CreateAssetRequest()
        {
            Inputs = new List<InputSettings> { new InputSettings($"mux://assets/{asset.Data.Id}") },
            PlaybackPolicies = new List<PlaybackPolicy> { _settings.PlaybackPolicy },
            VideoQuality = _settings.VideoQuality switch
            {
                VideoQuality.Basic => CreateAssetRequest.VideoQualityEnum.Basic,
                VideoQuality.Premium => CreateAssetRequest.VideoQualityEnum.Premium,
                VideoQuality.Plus => CreateAssetRequest.VideoQualityEnum.Plus,
                _ => CreateAssetRequest.VideoQualityEnum.Basic,
            },
            Test = _settings.TestModeEnabled,
            Meta = new AssetMetadata(title, creatorId, externalId),
        };

        return await _assetsApi.CreateAssetAsync(createRequest, cancellationToken);
    }

    internal async Task DeleteAsync(string id, CancellationToken token)
    {
        try { await _assetsApi.DeleteAssetAsync(id, token); }
        catch (Mux.Csharp.Sdk.Client.ApiException ex) when (ex.ErrorCode == 404) { }
        await AssetStatuses.Invalidate(id);
    }

    public void DeleteAsset(string assetId)
    {
        _assetsApi.DeleteAsset(assetId);
    }
}
