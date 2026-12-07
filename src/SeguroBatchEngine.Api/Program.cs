using System.Security.Cryptography;
using SeguroBatchEngine.Application.Services;
using SeguroBatchEngine.Domain.Interfaces;
using SeguroBatchEngine.Infrastructure.Messaging;
using SeguroBatchEngine.Infrastructure.Repositories;
using SeguroBatchEngine.Infrastructure.Services;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// 1. Conexão com SQL Server (Docker)
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Server=localhost,1433;Database=SeguroBatchDb;User Id=sa;Password=SuaSenhaForte@2026;TrustServerCertificate=True;";

builder.Services.AddScoped<IApoliceRepository>(_ => new ApoliceRepository(connectionString));

// 2. Conexão Singleton com RabbitMQ (cria fila + DLQ na inicialização)
var messageBus = await RabbitMqMessageBus.CreateAsync(
    hostName: "localhost",
    userName: "admin",
    password: "admin");
builder.Services.AddSingleton<IMessageBus>(messageBus);

// 3. Conexão Singleton com Redis (Idempotência)
var redisConnection = builder.Configuration.GetConnectionString("Redis") ?? "localhost:6379";
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnection));
builder.Services.AddSingleton<IIdempotencyService, RedisIdempotencyService>();
builder.Services.AddSingleton<IBatchTrackerService, RedisBatchTrackerService>();

// 4. Serviço de Orquestração do Pipeline
builder.Services.AddScoped<BatchIngestionService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/ping", () => "Pong!").WithName("Ping");

app.MapGet("/api/batches/{batchId:guid}", async (
    Guid batchId,
    IBatchTrackerService batchTracker) =>
{
    var status = await batchTracker.ObterStatusAsync(batchId);
    return status is null
        ? Results.NotFound(new { Mensagem = "Batch não encontrado ou expirado." })
        : Results.Ok(status);
})
.WithName("ObterStatusBatch");

// 5. Endpoint de Ingestão em Streaming com Idempotência de Lote (Camada 1)
app.MapPost("/api/apolices/upload", async (
    IFormFile arquivo,
    BatchIngestionService ingestionService,
    IIdempotencyService idempotencyService,
    CancellationToken ct) =>
{
    if (arquivo is null || arquivo.Length == 0)
        return Results.BadRequest("Envie um arquivo válido.");

    // Calcula o hash SHA-256 do conteúdo do arquivo
    string fileHash;
    using (var sha256 = SHA256.Create())
    await using (var hashStream = arquivo.OpenReadStream())
    {
        var hashBytes = await sha256.ComputeHashAsync(hashStream, ct);
        fileHash = Convert.ToHexString(hashBytes);
    }

    var chaveLote = $"lote:hash:{fileHash}";
    var loteNovo = await idempotencyService.TentarRegistrarChaveAsync(chaveLote, TimeSpan.FromHours(24));

    if (!loteNovo)
    {
        return Results.Conflict(new
        {
            Mensagem = "Este arquivo de lote já foi processado recentemente.",
            Hash = fileHash
        });
    }

    var batchId = Guid.NewGuid();

    try
    {
        await using var stream = arquivo.OpenReadStream();
        await ingestionService.ProcessarStreamAsync(stream, batchId, ct);

        return Results.Accepted($"/api/batches/{batchId}", new
        {
            BatchId = batchId,
            Mensagem = "Arquivo processado. Registros válidos salvos e exceções enviadas para fila de IA."
        });
    }
    catch
    {
        // Se ocorrer erro inesperado antes de concluir, libera a chave no Redis para permitir reenvio
        await idempotencyService.RemoverChaveAsync(chaveLote);
        throw;
    }
})
.DisableAntiforgery()
.WithName("UploadApolices");

app.Run();