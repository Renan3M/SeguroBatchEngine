using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SeguroBatchEngine.Domain.Interfaces;
using SeguroBatchEngine.Worker.Services;

namespace SeguroBatchEngine.Worker;

public sealed class FallbackAiWorker : BackgroundService
{
    private readonly AiApoliceExtractor _extractor;
    private readonly IApoliceRepository _repository;
    private readonly IIdempotencyService _idempotencyService;
    private readonly ILogger<FallbackAiWorker> _logger;
    private readonly IBatchTrackerService _batchTrackerService;
    private const string QueueName = "apolices.fallback.ai";

    public FallbackAiWorker(
        AiApoliceExtractor extractor,
        IApoliceRepository repository,
        IIdempotencyService idempotencyService,
        ILogger<FallbackAiWorker> logger,
        IBatchTrackerService batchTrackerService)
    {
        _extractor = extractor;
        _repository = repository;
        _idempotencyService = idempotencyService;
        _logger = logger;
        _batchTrackerService = batchTrackerService;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = "localhost",
            UserName = "admin",
            Password = "admin"
        };

        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        // Processa 1 mensagem por vez por instância para não estourar rate limit da API de IA
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            var json = Encoding.UTF8.GetString(ea.Body.ToArray());
            ApoliceFallbackEvent? evento = null;

            try
            {
                evento = JsonSerializer.Deserialize<ApoliceFallbackEvent>(json);
                if (evento is null)
                    throw new InvalidOperationException("Payload inválido na fila de fallback.");

                _logger.LogInformation("Processando via IA -> Batch: {BatchId} | Linha: {Linha}", evento.BatchId, evento.NumeroLinha);

                var apoliceRecuperada = await _extractor.ExtrairAsync(evento.ConteudoBruto, stoppingToken);

                if (apoliceRecuperada is null)
                    throw new InvalidOperationException("IA não conseguiu estruturar os dados obrigatórios da apólice.");

                var chaveApolice = $"apolice:processada:{apoliceRecuperada.NumeroApolice}";
                var podeGravar = await _idempotencyService.TentarRegistrarChaveAsync(chaveApolice, TimeSpan.FromDays(7));

                if (!podeGravar)
                {
                    _logger.LogWarning("Apólice {Numero} ignorada por duplicidade (Idempotência Redis).", apoliceRecuperada.NumeroApolice);
                    await _batchTrackerService.IncrementarMetricasAsync(evento.BatchId, ignoradasDuplicidade: 1);
                    await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
                    return;
                }

                try
                {
                    await _repository.InserirLoteAsync([apoliceRecuperada]);
                }
                catch
                {
                    await _idempotencyService.RemoverChaveAsync(chaveApolice);
                    throw;
                }

                await _batchTrackerService.IncrementarMetricasAsync(evento.BatchId, recuperadasPorIa: 1);
                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
                _logger.LogInformation("Apólice {Numero} recuperada pela IA e salva no SQL Server.", apoliceRecuperada.NumeroApolice);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha definitiva ao processar linha com IA. Enviando para DLQ.");
                if (evento is not null)
                {
                    await _batchTrackerService.IncrementarMetricasAsync(evento.BatchId, falhasDlq: 1);
                }
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(queue: QueueName, autoAck: false, consumer: consumer, cancellationToken: stoppingToken);

        // Mantém o Worker vivo até o encerramento da aplicação
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}