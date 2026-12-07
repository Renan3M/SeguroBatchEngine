using SeguroBatchEngine.Domain.Entities;

namespace SeguroBatchEngine.Domain.Interfaces;

public interface IBatchTrackerService
{
    Task IniciarBatchAsync(Guid batchId);
    Task IncrementarMetricasAsync(
        Guid batchId,
        long linhasLidas = 0,
        long salvasFastPath = 0,
        long ignoradasDuplicidade = 0,
        long enviadasParaIa = 0,
        long recuperadasPorIa = 0,
        long falhasDlq = 0);
    Task FinalizarLeituraApiAsync(Guid batchId);
    Task<BatchStatus?> ObterStatusAsync(Guid batchId);
}