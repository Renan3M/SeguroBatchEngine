using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using SeguroBatchEngine.Domain.Interfaces;
using SeguroBatchEngine.Infrastructure.Repositories;
using SeguroBatchEngine.Worker;
using SeguroBatchEngine.Worker.Services;

var builder = Host.CreateApplicationBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Server=localhost,1433;Database=SeguroBatchDb;User Id=sa;Password=SuaSenhaForte@2026;TrustServerCertificate=True;";

builder.Services.AddSingleton<IApoliceRepository>(_ => new ApoliceRepository(connectionString));

var apiKey = builder.Configuration["Ai:ApiKey"]
    ?? throw new InvalidOperationException("Chave 'Ai:ApiKey' não configurada nos User Secrets.");
var modelId = builder.Configuration["Ai:ModelId"] ?? "gemini-3.5-flash";

var handler = new SocketsHttpHandler
{
    PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    ConnectTimeout = TimeSpan.FromSeconds(10)
};

var httpClient = new HttpClient(handler)
{
    Timeout = TimeSpan.FromMinutes(3),
    DefaultRequestVersion = HttpVersion.Version11,
    DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact
};

var kernelBuilder = Kernel.CreateBuilder();
kernelBuilder.Services.AddSingleton<IChatCompletionService>(
    new GeminiDirectChatService(httpClient, apiKey, modelId));

builder.Services.AddSingleton(kernelBuilder.Build());
builder.Services.AddSingleton<AiApoliceExtractor>();
builder.Services.AddHostedService<FallbackAiWorker>();

var host = builder.Build();
host.Run();