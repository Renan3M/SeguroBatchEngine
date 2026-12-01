using SeguroBatchEngine.Application.Services;
using SeguroBatchEngine.Domain.Interfaces;
using SeguroBatchEngine.Infrastructure.Messaging;
using SeguroBatchEngine.Infrastructure.Repositories;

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

// 3. Serviço de Orquestração do Pipeline
builder.Services.AddScoped<BatchIngestionService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/ping", () => "Pong!").WithName("Ping");

// 4. Endpoint de Ingestão em Streaming (sem carregar o arquivo inteiro na RAM)
app.MapPost("/api/apolices/upload", async (IFormFile arquivo, BatchIngestionService ingestionService, CancellationToken ct) =>
{
    if (arquivo is null || arquivo.Length == 0)
        return Results.BadRequest("Envie um arquivo válido.");

    var batchId = Guid.NewGuid();
    await using var stream = arquivo.OpenReadStream();
    
    await ingestionService.ProcessarStreamAsync(stream, batchId, ct);

    return Results.Accepted($"/api/batches/{batchId}", new
    {
        BatchId = batchId,
        Mensagem = "Arquivo processado. Registros válidos salvos e exceções enviadas para fila de IA."
    });
})
.DisableAntiforgery() // Necessário para upload de arquivo via Swagger/Minimal API
.WithName("UploadApolices");

app.Run();