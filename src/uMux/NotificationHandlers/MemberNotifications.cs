using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.IO;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Services;
using Umbraco.Extensions;
using uMux.Services;

namespace uMux.NotificationHandlers;

public class MemberNotifications
    : NotificationHandlerBase,
        INotificationAsyncHandler<MemberDeletedNotification>,
        INotificationAsyncHandler<MemberSavingNotification>
{
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public MemberNotifications(
        ILogger<MemberNotifications> logger,
        IDataTypeService dataTypeService,
        IMuxService muxService,
        MediaFileManager mediaFileManager,
        SyncStore store
    ) : this(logger, dataTypeService, muxService, mediaFileManager) => Store = store;

    public MemberNotifications(
        ILogger<MemberNotifications> logger,
        IDataTypeService dataTypeService,
        IMuxService muxService,
        MediaFileManager mediaFileManager
    )
        : base(logger, dataTypeService, muxService, mediaFileManager) { }

    public Task HandleAsync(
        MemberDeletedNotification notification,
        CancellationToken cancellationToken
    ) => ProcessBatch(notification.DeletedEntities, TryDeleteSyncedUploadFilesFromMux, cancellationToken);

    public async Task HandleAsync(
        MemberSavingNotification notification,
        CancellationToken cancellationToken
    ) => await ProcessBatch(notification.SavedEntities, TrySyncUploadFilesToMux, cancellationToken);
}
