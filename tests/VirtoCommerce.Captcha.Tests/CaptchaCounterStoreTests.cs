using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Moq;
using StackExchange.Redis;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Services;
using Xunit;

#pragma warning disable CS0618 // The simple constructors of the Redis exceptions are enough for a test

namespace VirtoCommerce.Captcha.Tests;

public class CaptchaCounterStoreTests
{
    private static readonly TimeSpan _window = TimeSpan.FromMinutes(15);

    private readonly ManualTimeProvider _time = new();
    private readonly Mock<ICaptchaCounterStore> _shared = new();
    private readonly ListLogger<CaptchaGuard> _logger = new();

    [Fact]
    public async Task Memory_TheWindowStartsWithTheFirstIncrement()
    {
        var store = new MemoryCaptchaCounterStore(_time);

        Assert.Equal(1, await store.IncrementAsync("a", _window));
        _time.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(2, await store.IncrementAsync("a", _window));
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(0, await store.GetAsync("a"));
        Assert.Equal(1, await store.IncrementAsync("a", _window));
    }

    [Fact]
    public async Task Memory_AFlood_DropsTheCounters_ButNotTheUsedTokens()
    {
        var store = new MemoryCaptchaCounterStore(_time) { MaxCounters = 10 };
        var token = CaptchaCounterKeys.UsedToken("solved");
        await store.IncrementAsync(token, _window);
        for (var i = 0; i < 20; i++)
        {
            await store.IncrementAsync($"req:ip:{i}", _window);
        }

        _time.Advance(TimeSpan.FromMinutes(2));
        await store.IncrementAsync("next", _window);

        Assert.Equal(1, await store.GetAsync(token));
        Assert.Equal(0, await store.GetAsync("req:ip:1"));
    }

    [Fact]
    public async Task ARedisFailure_IsReplacedByMemory_AndRedisIsLeftAloneForAWhile()
    {
        _shared.Setup(x => x.IncrementAsync(It.IsAny<string>(), It.IsAny<TimeSpan>())).ThrowsAsync(new RedisConnectionException(ConnectionFailureType.SocketFailure, "down"));
        var store = CreateResilientStore();

        Assert.Equal(1, await store.IncrementAsync("a", _window));
        Assert.Equal(2, await store.IncrementAsync("a", _window));
        Assert.Equal(2, await store.GetAsync("a"));

        _shared.Verify(x => x.IncrementAsync("a", _window), Times.Once);
        Assert.Equal(CaptchaDecisionLog.EventIds.SharedCountersUnavailable, Assert.Single(_logger.Records).Id);

        _time.Advance(TimeSpan.FromSeconds(6));
        await store.IncrementAsync("a", _window);
        _shared.Verify(x => x.IncrementAsync("a", _window), Times.Exactly(2));
    }

    [Fact]
    public async Task ATokenUsedDuringTheOutage_IsStillUsed_WhenRedisIsBack()
    {
        var token = CaptchaCounterKeys.UsedToken("solved");
        _shared.SetupSequence(x => x.IncrementAsync(token, _window)).ThrowsAsync(new TimeoutException());
        _shared.Setup(x => x.GetAsync(token)).ReturnsAsync(0);
        var store = CreateResilientStore();
        await store.IncrementAsync(token, _window);

        _time.Advance(TimeSpan.FromSeconds(6));

        Assert.Equal(1, await store.GetAsync(token));
    }

    [Fact]
    public async Task ASlowRedis_DoesNotHoldTheRequestBack()
    {
        _shared.Setup(x => x.GetAsync("a")).Returns(new TaskCompletionSource<long>().Task);
        // The real clock: the timeout itself is under test
        var store = new ResilientCaptchaCounterStore(_shared.Object, new MemoryCaptchaCounterStore(TimeProvider.System), TimeProvider.System, CreateLog(TimeProvider.System));

        var value = await store.GetAsync("a").WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        Assert.Equal(0, value);
    }

    [Fact]
    public async Task AnOldRedis_IsNotWrittenTo()
    {
        var database = new Mock<IDatabase>();
        database.Setup(x => x.KeyExpireAsync(It.IsAny<RedisKey>(), It.IsAny<TimeSpan?>(), ExpireWhen.HasNoExpiry, It.IsAny<CommandFlags>()))
            .ThrowsAsync(new RedisServerException("ERR wrong number of arguments for 'expire' command"));
        var connection = new Mock<IConnectionMultiplexer>();
        connection.Setup(x => x.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(database.Object);
        var store = new RedisCaptchaCounterStore(connection.Object, Options.Create(new CaptchaOptions { RedisKeyPrefix = "app-1" }));

        await Assert.ThrowsAsync<NotSupportedException>(() => store.IncrementAsync("a", _window));
        await Assert.ThrowsAsync<NotSupportedException>(() => store.IncrementAsync("a", _window));

        database.Verify(x => x.KeyExpireAsync("app-1:probe", It.IsAny<TimeSpan?>(), ExpireWhen.HasNoExpiry, It.IsAny<CommandFlags>()), Times.Once);
        database.Verify(x => x.CreateBatch(It.IsAny<object>()), Times.Never);
    }

    private ResilientCaptchaCounterStore CreateResilientStore() => new(_shared.Object, new MemoryCaptchaCounterStore(_time), _time, CreateLog(_time));

    private CaptchaDecisionLog CreateLog(TimeProvider time) => new(new CaptchaMetrics(new TestMeterFactory()), time, _logger);
}
