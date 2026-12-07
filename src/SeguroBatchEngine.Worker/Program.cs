using System.Net;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using SeguroBatchEngine.Domain.Interfaces;
using SeguroBatchEngine.Infrastructure.Repositories;
using SeguroBatchEngine.Worker;
using SeguroBatchEngine.Worker.Services;
using SeguroBatchEngine.Infrastructure.Services;
using StackExchange.Redis;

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
var redisConnection = builder.Configuration.GetConnectionString("Redis") ?? "localhost:6379";
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnection));
builder.Services.AddSingleton<IIdempotencyService, RedisIdempotencyService>();
builder.Services.AddSingleton<IBatchTrackerService, RedisBatchTrackerService>();

var host = builder.Build();
host.Run();