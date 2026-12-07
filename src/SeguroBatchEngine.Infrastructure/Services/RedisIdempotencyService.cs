using SeguroBatchEngine.Domain.Interfaces;
using StackExchange.Redis;

namespace SeguroBatchEngine.Infrastructure.Services;

public sealed class RedisIdempotencyService : IIdempotencyService
{
    private readonly IDatabase _db;

    public RedisIdempotencyService(IConnectionMultiplexer redis)
    {
        _db = redis.GetDatabase();
    }

    public async Task<bool> TentarRegistrarChaveAsync(string chave, TimeSpan expiracao)
    {
        return await _db.StringSetAsync(
            key: chave,
            value: DateTime.UtcNow.ToString("O"),
            expiry: expiracao,
            when: When.NotExists);
    }

    public async Task RemoverChaveAsync(string chave)
    {
        await _db.KeyDeleteAsync(chave);
    }
}