using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Scoping;
using Umbraco.Cms.Core.Services;
using uMux.Models;

namespace uMux.Services;

internal sealed record SyncJob(Guid Id, Guid Node, string Kind, string Property, string Upload,
    string? Delete = null, string? Uploaded = null, string? Hash = null, int Attempts = 0, int Failures = 0, DateTime Due = default);

// Umbraco's key-value service has no delete operation. Reuse a bounded set of keys
// and remove entries from their bucket under the same lock used by the service.
public sealed class SyncStore(IKeyValueService values, ICoreScopeProvider scopes, IMemoryCache cache)
{
    private const string Prefix = "umux:";
    private const string Pending = Prefix + "pending:";
    private static string Key(Guid id) => Pending + (id.ToByteArray()[0] & 31);
    private static string Completed(Guid id) => "umux:result:" + id.ToString("N")[..3];

    private Dictionary<Guid, T> Read<T>(string key) => values.GetValue(key) is { } json
        ? JsonSerializer.Deserialize<Dictionary<Guid, T>>(json)! : [];

    private void Write<T>(string key, Dictionary<Guid, T> entries) =>
        values.SetValue(key, JsonSerializer.Serialize(entries));

    internal MuxValue? Result(Guid id)
    {
        if (cache.TryGetValue((Prefix, id), out MuxValue? cached)) return cached;
        var result = Read<MuxValue>(Completed(id)).GetValueOrDefault(id);
        return cache.Set((Prefix, id), result, new MemoryCacheEntryOptions().SetSize(1)
            .SetAbsoluteExpiration(result == null ? TimeSpan.FromSeconds(2) : TimeSpan.FromMinutes(10)));
    }

    private void Add(SyncJob job)
    {
        var jobs = Read<SyncJob>(Key(job.Id));
        jobs.Add(job.Id, job);
        Write(Key(job.Id), jobs);
    }

    private void EnqueueDelete(string? asset)
    {
        if (!string.IsNullOrEmpty(asset)) Add(new SyncJob(Guid.NewGuid(), default, "", "", "", Delete: asset));
    }

    internal MuxValue? Schedule(IContentBase node, string property, string alias, string? src, MuxValue? previous)
    {
        using var scope = scopes.CreateCoreScope();
        scope.WriteLock(Umbraco.Cms.Core.Constants.Locks.KeyValues);
        if (previous?.JobId is Guid old)
        {
            var results = Read<MuxValue>(Completed(old));
            if (results.Remove(old, out var result))
            {
                if (!result.Failed) previous = result;
                Write(Completed(old), results);
                cache.Remove((Prefix, old));
            }
            var jobs = Read<SyncJob>(Key(old));
            if (jobs.Remove(old, out var pending))
            {
                Write(Key(old), jobs);
                EnqueueDelete(pending.Uploaded);
            }
        }

        MuxValue? next = null;
        if (string.IsNullOrWhiteSpace(src)) EnqueueDelete(previous?.MuxAssetId);
        else
        {
            var kind = node switch { IMedia => "media", IMember => "member", _ => "content" };
            var job = new SyncJob(Guid.NewGuid(), node.Key, kind, property, alias);
            Add(job);
            next = new MuxValue { JobId = job.Id, Src = src, MuxAssetId = previous?.MuxAssetId,
                PlaybackId = previous?.PlaybackId, Sha256 = previous?.Sha256 };
        }
        scope.Complete();
        return next;
    }

    internal IEnumerable<SyncJob> Due()
    {
        if (values.FindByKeyPrefix(Pending) is not { } buckets) yield break;
        foreach (var json in buckets.Values)
            if (json != null)
                foreach (var job in JsonSerializer.Deserialize<Dictionary<Guid, SyncJob>>(json)!.Values)
                    if (job.Due <= DateTime.UtcNow) yield return job;
    }

    // Compare the entire leased job to prevent stale workers from publishing a superseded upload.
    internal bool Update(SyncJob original, SyncJob? next, MuxValue? result = null, string? replaced = null)
    {
        using var scope = scopes.CreateCoreScope();
        scope.WriteLock(Umbraco.Cms.Core.Constants.Locks.KeyValues);
        var key = Key(original.Id);
        var jobs = Read<SyncJob>(key);
        var current = jobs.GetValueOrDefault(original.Id) == original;
        if (current)
        {
            if (next == null) jobs.Remove(original.Id);
            else jobs[original.Id] = next;
            Write(key, jobs);
            if (result != null)
            {
                var results = Read<MuxValue>(Completed(original.Id));
                results[original.Id] = result;
                Write(Completed(original.Id), results);
                cache.Remove((Prefix, original.Id));
            }
            EnqueueDelete(replaced);
        }
        scope.Complete();
        return current;
    }
}
