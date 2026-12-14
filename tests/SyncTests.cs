using Mux.Csharp.Sdk.Model;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Umbraco.Cms.Core.Events;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Scoping;
using Umbraco.Cms.Core.Services;
using uMux.Services;
using uMux.Models;
using uMux.Controllers;
using uMux.Enums;
using Xunit;

public class SyncTests
{
    private readonly Dictionary<string, string> _data = new();

    private SyncStore Store()
    {
        var values = Substitute.For<IKeyValueService>();
        values.GetValue(Arg.Any<string>()).Returns(c => _data.GetValueOrDefault(c.Arg<string>()));
        values.When(x => x.SetValue(Arg.Any<string>(), Arg.Any<string>()))
            .Do(c => _data[(string)c[0]] = (string)c[1]);
        values.FindByKeyPrefix(Arg.Any<string>()).Returns(c =>
            _data.Where(p => p.Key.StartsWith(c.Arg<string>())).ToDictionary(p => p.Key, p => (string?)p.Value));
        var scopes = Substitute.For<ICoreScopeProvider>();
        scopes.CreateCoreScope().Returns(Substitute.For<ICoreScope>());
        return new SyncStore(values, scopes, new MemoryCache(new MemoryCacheOptions()));
    }

    [Fact]
    public void RestartAndReplacementRejectStaleWorkerAndRetainLastPlayback()
    {
        var node = Substitute.For<IMedia>();
        var store = Store();
        var pending = store.Schedule(node, "video", "file", "a", null);
        var second = Store();
        var job = Assert.Single(second.Due());
        var leased = job with { Due = DateTime.UtcNow.AddMinutes(10) };
        Assert.True(second.Update(job, leased));
        Assert.False(store.Update(job, leased));
        Assert.Empty(store.Due());
        var next = store.Schedule(node, "video", "file", "b", pending);
        Assert.False(second.Update(leased, null, new MuxValue { MuxAssetId = "old" }));
        var replacement = Assert.Single(store.Due());
        Assert.Equal(next!.JobId, replacement.Id);
        Assert.True(store.Update(replacement, null, new MuxValue { MuxAssetId = "current", PlaybackId = "url" }));
        Assert.Equal("current", second.Result(replacement.Id)?.MuxAssetId);
        Assert.Equal("url", store.Schedule(node, "video", "file", "c", next)?.PlaybackId);
    }

    [Fact]
    public void DeletingInFlightUploadSchedulesCleanup()
    {
        var node = Substitute.For<IMedia>();
        var store = Store();
        var pending = store.Schedule(node, "video", "file", "a", null);
        var job = Assert.Single(store.Due());
        Assert.True(store.Update(job, job with { Uploaded = "uploaded" }));
        Assert.Null(store.Schedule(node, "video", "file", null, pending));
        Assert.Equal("uploaded", Assert.Single(store.Due()).Delete);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WriteBackOnlyUpdatesTheCurrentVideo(bool current)
    {
        var node = Substitute.For<IMedia>();
        var store = Store();
        var pending = store.Schedule(node, "video", "file", "a", null)!;
        var job = Assert.Single(store.Due());
        var uploaded = job with { Uploaded = "new", Hash = "digest" };
        Assert.True(store.Update(job, uploaded));
        node.GetValue<string>("file").Returns(current ? "a" : "different");
        node.GetValue<string>("video").Returns(JsonSerializer.Serialize(pending));
        var media = Substitute.For<IMediaService>();
        media.GetById(job.Node).Returns(node);
        media.Save(node).Returns(OperationResult.Attempt.Succeed(new EventMessages()));
        var scopes = Substitute.For<ICoreScopeProvider>();
        scopes.CreateCoreScope().Returns(Substitute.For<ICoreScope>());
        using var services = new ServiceCollection().AddSingleton(media).AddSingleton(scopes).BuildServiceProvider();
        await SyncWorker.Complete(services, store, uploaded, pending, "play");
        if (current)
        {
            node.Received().SetValue("video", Arg.Is<string>(s => s.Contains("new") && s.Contains("play")));
            media.Received(1).Save(node);
            Assert.Equal("new", store.Result(job.Id)?.MuxAssetId);
        }
        else
        {
            media.DidNotReceive().Save(node);
            Assert.Equal("new", Assert.Single(store.Due()).Delete);
        }
    }

    [Fact]
    public async Task ConcurrentStatusChecksShareOneRequest()
    {
        var service = Substitute.For<IMuxService>();
        var api = new MuxApiController(service);
        var id = Guid.NewGuid().ToString();
        var reply = new TaskCompletionSource<AssetResponse>();
        service.GetAsset(id).Returns(reply.Task);
        var requests = Enumerable.Range(0, 10).Select(_ => api.GetStatus(id)).ToArray();
        reply.SetResult(new AssetResponse(new Asset(status: Asset.StatusEnum.Ready)));
        Assert.All(await Task.WhenAll(requests), status => Assert.Equal(AssetStatus.Ready, status));
        await service.Received(1).GetAsset(id);
    }
}
