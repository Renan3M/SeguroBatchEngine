using System.Threading.Channels;
using SeguroBatchEngine.Domain.Entities;
using SeguroBatchEngine.Domain.Interfaces;

namespace SeguroBatchEngine.Application.Services;

public class BatchIngestionService
{
    private readonly IApoliceRepository _repository;
    private readonly IMessageBus _messageBus;
    private readonly IIdempotencyService _idempotencyService;
    private readonly IBatchTrackerService _batchTracker;
    private const int BatchSize = 1000;

    public BatchIngestionService(
        IApoliceRepository repository,
        IMessageBus messageBus,
        IIdempotencyService idempotencyService,
        IBatchTrackerService batchTracker)
    {
        _repository = repository;
        _messageBus = messageBus;
        _idempotencyService = idempotencyService;
        _batchTracker = batchTracker;
    }

    public async Task ProcessarStreamAsync(Stream arquivoStream, Guid batchId, CancellationToken ct = default)
    {
        await _batchTracker.IniciarBatchAsync(batchId);

        var channel = Channel.CreateBounded<Apolice>(new BoundedChannelOptions(5000)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = true,
            SingleReader = false
        });

        var consumerTask = Task.Run(async () =>
        {
            var loteAtual = new List<Apolice>(BatchSize);

            await foreach (var apolice in channel.Reader.ReadAllAsync(ct))
            {
                loteAtual.Add(apolice);

                if (loteAtual.Count >= BatchSize)
                {
                    await PersistirLoteAsync(batchId, loteAtual);
                    loteAtual.Clear();
                }
            }

            if (loteAtual.Count > 0)
            {
                await PersistirLoteAsync(batchId, loteAtual);
            }
        }, ct);

        using var reader = new StreamReader(arquivoStream);
        int numeroLinha = 0;

        while (await reader.ReadLineAsync(ct) is { } linha)
        {
            numeroLinha++;
            if (string.IsNullOrWhiteSpace(linha)) continue;

            await _batchTracker.IncrementarMetricasAsync(batchId, linhasLidas: 1);

            if (ApoliceParser.TryParse(linha, out var apolice) && apolice is not null)
            {
                var chaveApolice = $"apolice:processada:{apolice.NumeroApolice}";
                var podeGravar = await _idempotencyService.TentarRegistrarChaveAsync(chaveApolice, TimeSpan.FromDays(7));

                if (!podeGravar)
                {
                    await _batchTracker.IncrementarMetricasAsync(batchId, ignoradasDuplicidade: 1);
                    continue;
                }

                await channel.Writer.WriteAsync(apolice, ct);
            }
            else
            {
                var evento = new ApoliceFallbackEvent(batchId, numeroLinha, linha, DateTime.UtcNow);
                await _messageBus.PublicarFallbackAsync(evento, ct);
                await _batchTracker.IncrementarMetricasAsync(batchId, enviadasParaIa: 1);
            }
        }

        channel.Writer.Complete();
        await consumerTask;
        await _batchTracker.FinalizarLeituraApiAsync(batchId);
    }

    private async Task PersistirLoteAsync(Guid batchId, List<Apolice> lote)
    {
        try
        {
            await _repository.InserirLoteAsync(lote);
            await _batchTracker.IncrementarMetricasAsync(batchId, salvasFastPath: lote.Count);
        }
        catch
        {
            foreach (var item in lote)
            {
                await _idempotencyService.RemoverChaveAsync($"apolice:processada:{item.NumeroApolice}");
            }
            throw;
        }
    }
}