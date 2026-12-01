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
    private readonly ILogger<FallbackAiWorker> _logger;
    private const string QueueName = "apolices.fallback.ai";

    public FallbackAiWorker(
        AiApoliceExtractor extractor,
        IApoliceRepository repository,
        ILogger<FallbackAiWorker> logger)
    {
        _extractor = extractor;
        _repository = repository;
        _logger = logger;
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

            try
            {
                var evento = JsonSerializer.Deserialize<ApoliceFallbackEvent>(json);
                if (evento is null)
                    throw new InvalidOperationException("Payload inválido na fila de fallback.");

                _logger.LogInformation("Processando via IA -> Batch: {BatchId} | Linha: {Linha}", evento.BatchId, evento.NumeroLinha);

                var apoliceRecuperada = await _extractor.ExtrairAsync(evento.ConteudoBruto, stoppingToken);

                if (apoliceRecuperada is null)
                    throw new InvalidOperationException("IA não conseguiu estruturar os dados obrigatórios da apólice.");

                await _repository.InserirLoteAsync([apoliceRecuperada]);

                // Confirma processamento com sucesso
                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
                _logger.LogInformation("Apólice {Numero} recuperada pela IA e salva no SQL Server.", apoliceRecuperada.NumeroApolice);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha definitiva ao processar linha com IA. Enviando para DLQ.");
                // requeue: false encaminha direto para a Dead Letter Queue configurada
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(queue: QueueName, autoAck: false, consumer: consumer, cancellationToken: stoppingToken);

        // Mantém o Worker vivo até o encerramento da aplicação
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}