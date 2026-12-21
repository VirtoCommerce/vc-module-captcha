using System;
using System.Threading.Tasks;
using StackExchange.Redis;
using VirtoCommerce.Captcha.Core.Services;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Counters shared by every platform instance, in the Redis the platform already uses.
/// </summary>
public class RedisCaptchaCounterStore(IConnectionMultiplexer connection) : ICaptchaCounterStore
{
    private const string _prefix = "vc:captcha:";

    public async Task<long> IncrementAsync(string key, TimeSpan window)
    {
        var database = connection.GetDatabase();
        var redisKey = new RedisKey(_prefix + key);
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
        var value = await connection.GetDatabase().StringGetAsync(new RedisKey(_prefix + key));
        return value.HasValue && value.TryParse(out long result) ? result : 0;
    }

    public Task ResetAsync(string key)
    {
        return connection.GetDatabase().KeyDeleteAsync(new RedisKey(_prefix + key));
    }
}
