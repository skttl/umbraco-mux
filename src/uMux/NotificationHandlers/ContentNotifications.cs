using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.IO;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Services;
using uMux.Services;

namespace uMux.NotificationHandlers;

public class ContentNotifications
    : NotificationHandlerBase,
        INotificationHandler<ContentCopyingNotification>,
        INotificationAsyncHandler<ContentDeletedBlueprintNotification>,
        INotificationAsyncHandler<ContentDeletedNotification>,
        INotificationHandler<ContentSavedBlueprintNotification>,
        INotificationAsyncHandler<ContentSavingNotification>
{
    private readonly IContentService _contentService;

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public ContentNotifications(
        ILogger<ContentNotifications> logger,
        IContentService contentService,
        IDataTypeService dataTypeService,
        IMuxService muxService,
        MediaFileManager mediaFileManager,
        SyncStore store
    ) : this(logger, contentService, dataTypeService, muxService, mediaFileManager) => Store = store;

    public ContentNotifications(
        ILogger<ContentNotifications> logger,
        IContentService contentService,
        IDataTypeService dataTypeService,
        IMuxService muxService,
        MediaFileManager mediaFileManager
    )
        : base(logger, dataTypeService, muxService, mediaFileManager)
    {
        _contentService = contentService;
    }

    public void Handle(ContentCopyingNotification notification) =>
        ResetMuxValuesWithoutDeleting(notification.Copy);

    public async Task HandleAsync(
        ContentDeletedBlueprintNotification notification,
        CancellationToken cancellationToken
    ) => await ProcessBatch(notification.DeletedBlueprints, TryDeleteSyncedUploadFilesFromMux, cancellationToken);

    public async Task HandleAsync(
        ContentDeletedNotification notification,
        CancellationToken cancellationToken
    ) => await ProcessBatch(notification.DeletedEntities, TryDeleteSyncedUploadFilesFromMux, cancellationToken);

    public void Handle(ContentSavedBlueprintNotification notification)
    {
        if (ResetMuxValuesWithoutDeleting(notification.SavedBlueprint))
        {
            _contentService.SaveBlueprint(
                notification.SavedBlueprint,
                notification.CreatedFromContent
            );
        }
    }

    public async Task HandleAsync(
        ContentSavingNotification notification,
        CancellationToken cancellationToken
    ) => await ProcessBatch(notification.SavedEntities, TrySyncUploadFilesToMux, cancellationToken);
}
