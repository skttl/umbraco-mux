using System.Text.Json;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.PropertyEditors;
using uMux.Models;
using uMux.Services;

namespace uMux.PropertyEditors;

public class SyncPropertyValueConverter : PropertyValueConverterBase
{
    private readonly SyncStore? _store;

    public SyncPropertyValueConverter() { }
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public SyncPropertyValueConverter(SyncStore store) => _store = store;

    // Completion changes independently of Umbraco's published snapshot.
    public override PropertyCacheLevel GetPropertyCacheLevel(IPublishedPropertyType propertyType) =>
        PropertyCacheLevel.None;

    public override bool IsConverter(IPublishedPropertyType propertyType)
    {
        return propertyType.EditorAlias == Constants.PropertyEditorSchema;
    }

    public override Type GetPropertyValueType(IPublishedPropertyType propertyType) =>
        typeof(MuxValue);

    public override object? ConvertIntermediateToObject(
        IPublishedElement owner,
        IPublishedPropertyType propertyType,
        PropertyCacheLevel referenceCacheLevel,
        object? inter,
        bool preview
    )
    {
        if (inter is not string value || !value.StartsWith('{')) return null;
        var stored = JsonSerializer.Deserialize<MuxValue>(value);
        if (stored?.JobId is not Guid id) return stored;
        var result = _store?.Result(id);
        if (result is { Failed: false }) return result;
        return stored.PlaybackId == null ? null : stored;
    }
}
