using System.Text.Json;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.IO;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;
using Umbraco.Extensions;
using uMux.Models;
using uMux.Services;

namespace uMux.NotificationHandlers;

public abstract class NotificationHandlerBase
{
    protected SyncStore? Store { get; init; }
    private readonly Dictionary<Guid, string?> _aliases = [];

    protected async Task ProcessBatch(IEnumerable<IContentBase> nodes,
        Func<IContentBase, Task<bool>> process, CancellationToken token)
    {
        _aliases.Clear();
        foreach (var node in nodes)
        {
            token.ThrowIfCancellationRequested();
            await process(node);
        }
    }

    private readonly ILogger<NotificationHandlerBase> _logger;
    private readonly IDataTypeService _dataTypeService;
    private readonly IMuxService _muxService;
    private readonly MediaFileManager _mediaFileManager;

    public NotificationHandlerBase(
        ILogger<NotificationHandlerBase> logger,
        IDataTypeService dataTypeService,
        IMuxService muxService,
        MediaFileManager mediaFileManager)
    {
        _logger = logger;
        _dataTypeService = dataTypeService;
        _muxService = muxService;
        _mediaFileManager = mediaFileManager;
    }

    public async Task<bool> TryDeleteSyncedUploadFilesFromMux(IContentBase node)
    {
        try
        {
            return await DeleteSyncedUploadFilesFromMux(node);
        }
        catch
        {
            _logger.LogError(
                "An error occurred while deleting synced upload files from Mux for content with ID {ContentId}",
                node.Id
            );
            return false;
        }
    }

    public async Task<bool> TrySyncUploadFilesToMux(IContentBase node)
    {
        try
        {
            return await SyncUploadFilesToMux(node);
        }
        catch
        {
            _logger.LogError(
                "An error occurred while syncing upload files to Mux for content with ID {ContentId}",
                node.Id
            );
            return false;
        }
    }

    /// <summary>
    /// Syncs upload files to Mux when the content has uMux sync properties.
    /// </summary>
    /// <param name="node"></param>
    /// <returns>boolean indicating if any changes were made</returns>
    public async Task<bool> SyncUploadFilesToMux(IContentBase node)
    {
        var isUpdated = false;

        var muxSyncProperties = node.Properties.Where(x =>
            x.PropertyType.PropertyEditorAlias == Constants.PropertyEditorSchema
        );

        foreach (var muxSyncProperty in muxSyncProperties)
        {
            var key = muxSyncProperty.PropertyType.DataTypeKey;
            if (!_aliases.TryGetValue(key, out var uploadPropertyAlias))
            {
                var dataType = await _dataTypeService.GetAsync(key);
                uploadPropertyAlias = dataType?.ConfigurationData.TryGetValue(Constants.UploadPropertyAlias, out var alias) == true
                    ? alias as string : null;
                _aliases[key] = uploadPropertyAlias;
            }
            if (string.IsNullOrWhiteSpace(uploadPropertyAlias)) continue;

            var existingStringValue = node.GetValue<string>(muxSyncProperty.Alias);

            var existingValue =
                existingStringValue.IsNullOrWhiteSpace() is false
                && existingStringValue.StartsWith("{")
                    ? JsonSerializer.Deserialize<MuxValue>(existingStringValue)
                    : null;

            var src = node.GetValue<string>(uploadPropertyAlias);
            if (!node.IsPropertyDirty(uploadPropertyAlias) && existingValue?.Src == src
                && !(existingValue?.JobId is Guid job && Store?.Result(job)?.Failed == true))
                continue;

            MuxValue? next = null;
            if (Store != null)
            {
                next = Store.Schedule(node, muxSyncProperty.Alias, uploadPropertyAlias, src, existingValue);
            }
            else
            {
                // Preserve direct invocation through the original handler constructors.
                if (!string.IsNullOrWhiteSpace(src))
                {
                    var (asset, hash) = await SyncWorker.Upload(_mediaFileManager, _muxService, node,
                        uploadPropertyAlias, existingValue ?? new MuxValue(), default);
                    if (asset == null) continue;
                    if (asset.Data.PlaybackIds?.FirstOrDefault()?.Id == null)
                        asset = await _muxService.GetAsset(asset.Data.Id!) ?? throw new InvalidOperationException();
                    next = new MuxValue { Src = src, MuxAssetId = asset.Data.Id,
                        PlaybackId = asset.Data.PlaybackIds?.FirstOrDefault()?.Id, Sha256 = hash };
                }
                if (!string.IsNullOrWhiteSpace(existingValue?.MuxAssetId))
                    _muxService.DeleteAsset(existingValue.MuxAssetId);
            }
            node.SetValue(muxSyncProperty.Alias, next == null ? null : JsonSerializer.Serialize(next));
            isUpdated = true;
        }

        return isUpdated;
    }

    /// <summary>
    /// Deletes the files from Mux if the content has any uMux sync properties.
    /// </summary>
    /// <param name="node"></param>
    /// <returns>boolean indicating if any changes were made</returns>
    public async Task<bool> DeleteSyncedUploadFilesFromMux(IContentBase node)
    {
        var isUpdated = false;

        var muxSyncProperties = node.Properties.Where(x =>
            x.PropertyType.PropertyEditorAlias == Constants.PropertyEditorSchema
        );

        foreach (var muxSyncProperty in muxSyncProperties)
        {
            var existingStringValue = node.GetValue<string>(muxSyncProperty.Alias);

            var existingValue =
                existingStringValue.IsNullOrWhiteSpace() is false
                && existingStringValue.StartsWith("{")
                    ? JsonSerializer.Deserialize<MuxValue>(existingStringValue)
                    : null;

            if (existingValue is null || (existingValue.JobId == null && existingValue.MuxAssetId.IsNullOrWhiteSpace()))
            {
                continue;
            }

            if (Store != null) Store.Schedule(node, muxSyncProperty.Alias, "", null, existingValue);
            else if (existingValue.MuxAssetId != null) _muxService.DeleteAsset(existingValue.MuxAssetId);
            node.SetValue(muxSyncProperty.Alias, null);
            isUpdated = true;
        }

        return isUpdated;
    }

    public static bool ResetMuxValuesWithoutDeleting(IContentBase node)
    {
        var isUpdated = false;

        var muxSyncProperties = node.Properties.Where(x =>
            x.PropertyType.PropertyEditorAlias == Constants.PropertyEditorSchema
        );

        foreach (var muxSyncProperty in muxSyncProperties)
        {
            node.SetValue(muxSyncProperty.Alias, null);
            isUpdated = isUpdated || node.IsPropertyDirty(muxSyncProperty.Alias);
        }

        return isUpdated;
    }
}
