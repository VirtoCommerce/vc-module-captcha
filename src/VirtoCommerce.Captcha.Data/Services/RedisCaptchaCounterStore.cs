using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Counters shared by every platform instance, in the Redis the platform already uses. Needs Redis 7.0 or newer (EXPIRE with NX).
/// </summary>
public class RedisCaptchaCounterStore(IConnectionMultiplexer connection, IOptions<CaptchaOptions> options) : ICaptchaCounterStore
{
    public const string MinRedisVersion = "7.0";

    private readonly string _prefix = options.Value.RedisKeyPrefix;

    // Null until Redis has answered once
    private bool? _isSupported;

    public async Task<long> IncrementAsync(string key, TimeSpan window)
    {
        await EnsureSupportedAsync();

        var database = connection.GetDatabase();
        var redisKey = GetKey(key);
        // The expiry is set on every call but only takes when the key has none, so a lost first call cannot leave a key that never expires
        var batch = database.CreateBatch();
        var increment = batch.StringIncrementAsync(redisKey);
        var expire = batch.KeyExpireAsync(redisKey, window, ExpireWhen.HasNoExpiry);
        batch.Execute();
        await Task.WhenAll(increment, expire);

        return await increment;
    }

    public async Task<long> GetAsync(string key)
    {
        await EnsureSupportedAsync();

        var value = await connection.GetDatabase().StringGetAsync(GetKey(key));
        return value.HasValue && value.TryParse(out long result) ? result : 0;
    }

    public async Task ResetAsync(string key)
    {
        await EnsureSupportedAsync();
        await connection.GetDatabase().KeyDeleteAsync(GetKey(key));
    }

    /// <summary>
    /// Throws <see cref="NotSupportedException"/> on an older Redis: there a counter would never expire. Asks Redis itself with the command
    /// the counters need, because a managed Redis may hide its version.
    /// </summary>
    public async Task EnsureSupportedAsync()
    {
        if (_isSupported == null)
        {
            try
            {
                // Changes nothing: the key does not exist
                await connection.GetDatabase().KeyExpireAsync(GetKey("probe"), TimeSpan.FromSeconds(1), ExpireWhen.HasNoExpiry);
                _isSupported = true;
            }
            catch (RedisServerException ex) when (ex.Message.StartsWith("ERR", StringComparison.Ordinal))
            {
                _isSupported = false;
            }
        }

        if (_isSupported == false)
        {
            throw new NotSupportedException($"Captcha counters need Redis {MinRedisVersion} or newer.");
        }
    }

    private RedisKey GetKey(string key) => new($"{_prefix}:{key}");
}
