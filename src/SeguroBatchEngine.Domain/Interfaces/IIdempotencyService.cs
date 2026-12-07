namespace SeguroBatchEngine.Domain.Interfaces;

public interface IIdempotencyService
{
    Task<bool> TentarRegistrarChaveAsync(string chave, TimeSpan expiracao);
    Task RemoverChaveAsync(string chave);
}