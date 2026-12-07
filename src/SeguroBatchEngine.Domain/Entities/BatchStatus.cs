namespace SeguroBatchEngine.Domain.Entities;

public sealed record BatchStatus(
    Guid BatchId,
    string Status,
    long TotalLinhasLidas,
    long SalvasFastPath,
    long IgnoradasDuplicidade,
    long EnviadasParaIa,
    long RecuperadasPorIa,
    long FalhasDlq,
    DateTime CriadoEmUtc)
{
    public long PendentesIa => Math.Max(0, EnviadasParaIa - (RecuperadasPorIa + FalhasDlq));
}