using SeguroBatchEngine.Domain.Entities;
using SeguroBatchEngine.Domain.Interfaces;
using StackExchange.Redis;

namespace SeguroBatchEngine.Infrastructure.Services;

public sealed class RedisBatchTrackerService : IBatchTrackerService
{
    private readonly IDatabase _db;
    private static readonly TimeSpan ExpiracaoBatch = TimeSpan.FromDays(7);

    public RedisBatchTrackerService(IConnectionMultiplexer redis)
    {
        _db = redis.GetDatabase();
    }

    private static string ObterChave(Guid batchId) => $"batch:status:{batchId}";

    public async Task IniciarBatchAsync(Guid batchId)
    {
        var key = ObterChave(batchId);
        await _db.HashSetAsync(key,
        [
            new HashEntry("status", "ProcessandoLeitura"),
            new HashEntry("criadoEmUtc", DateTime.UtcNow.ToString("O")),
            new HashEntry("linhasLidas", 0),
            new HashEntry("salvasFastPath", 0),
            new HashEntry("ignoradasDuplicidade", 0),
            new HashEntry("enviadasParaIa", 0),
            new HashEntry("recuperadasPorIa", 0),
            new HashEntry("falhasDlq", 0)
        ]);
        await _db.KeyExpireAsync(key, ExpiracaoBatch);
    }

    public async Task IncrementarMetricasAsync(
        Guid batchId,
        long linhasLidas = 0,
        long salvasFastPath = 0,
        long ignoradasDuplicidade = 0,
        long enviadasParaIa = 0,
        long recuperadasPorIa = 0,
        long falhasDlq = 0)
    {
        var key = ObterChave(batchId);
        var tasks = new List<Task>();

        if (linhasLidas != 0) tasks.Add(_db.HashIncrementAsync(key, "linhasLidas", linhasLidas));
        if (salvasFastPath != 0) tasks.Add(_db.HashIncrementAsync(key, "salvasFastPath", salvasFastPath));
        if (ignoradasDuplicidade != 0) tasks.Add(_db.HashIncrementAsync(key, "ignoradasDuplicidade", ignoradasDuplicidade));
        if (enviadasParaIa != 0) tasks.Add(_db.HashIncrementAsync(key, "enviadasParaIa", enviadasParaIa));
        if (recuperadasPorIa != 0) tasks.Add(_db.HashIncrementAsync(key, "recuperadasPorIa", recuperadasPorIa));
        if (falhasDlq != 0) tasks.Add(_db.HashIncrementAsync(key, "falhasDlq", falhasDlq));

        if (tasks.Count > 0)
            await Task.WhenAll(tasks);
    }

    public async Task FinalizarLeituraApiAsync(Guid batchId)
    {
        var key = ObterChave(batchId);
        await _db.HashSetAsync(key, "status", "LeituraConcluida");
    }

    public async Task<BatchStatus?> ObterStatusAsync(Guid batchId)
    {
        var entries = await _db.HashGetAllAsync(ObterChave(batchId));
        if (entries.Length == 0)
            return null;

        var dict = entries.ToDictionary(e => e.Name.ToString(), e => e.Value.ToString());

        long GetLong(string field) => dict.TryGetValue(field, out var val) && long.TryParse(val, out var n) ? n : 0;

        var statusBase = dict.GetValueOrDefault("status", "Desconhecido");
        var enviadasIa = GetLong("enviadasParaIa");
        var recuperadasIa = GetLong("recuperadasPorIa");
        var falhasDlq = GetLong("falhasDlq");

        // Se a API já terminou de ler e o Worker já processou toda a fila de IA, marca como Concluido
        var statusFinal = statusBase == "LeituraConcluida" && (recuperadasIa + falhasDlq) >= enviadasIa
            ? "Concluido"
            : statusBase == "LeituraConcluida"
                ? "AguardandoWorkerIa"
                : statusBase;

        var criadoEm = dict.TryGetValue("criadoEmUtc", out var dtStr) && DateTime.TryParse(dtStr, out var dt)
            ? dt.ToUniversalTime()
            : DateTime.UtcNow;

        return new BatchStatus(
            BatchId: batchId,
            Status: statusFinal,
            TotalLinhasLidas: GetLong("linhasLidas"),
            SalvasFastPath: GetLong("salvasFastPath"),
            IgnoradasDuplicidade: GetLong("ignoradasDuplicidade"),
            EnviadasParaIa: enviadasIa,
            RecuperadasPorIa: recuperadasIa,
            FalhasDlq: falhasDlq,
            CriadoEmUtc: criadoEm
        );
    }
}