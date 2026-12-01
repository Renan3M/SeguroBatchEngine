using System.Text.Json;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Polly;
using Polly.Retry;
using SeguroBatchEngine.Domain.Entities;
using SeguroBatchEngine.Worker.Models;

namespace SeguroBatchEngine.Worker.Services;

public sealed class AiApoliceExtractor
{
    private readonly IChatCompletionService _chatService;
    private readonly AsyncRetryPolicy _retryPolicy;

    public AiApoliceExtractor(Kernel kernel)
    {
        _chatService = kernel.GetRequiredService<IChatCompletionService>();

       _retryPolicy = Policy
            .Handle<Exception>()
            .WaitAndRetryAsync(
                retryCount: 2,
                sleepDurationProvider: tentativa => TimeSpan.FromSeconds(15 * tentativa));
    }

    public async Task<Apolice?> ExtrairAsync(string textoBruto, CancellationToken ct)
    {
        var prompt = $$"""
            Você é um especialista em extração de dados de seguros.
            Extraia os dados da apólice a partir do texto abaixo e retorne EXCLUSIVAMENTE um objeto JSON com esta estrutura exata:
            {
              "numeroApolice": "string",
              "cpfCnpjSegurado": "apenas digitos",
              "valorPremio": 0.00,
              "dataInicioVigencia": "yyyy-MM-dd",
              "dataFimVigencia": "yyyy-MM-dd"
            }

            Regras:
            - "cpfCnpjSegurado": apenas dígitos (remova pontos, traços e barras).
            - "valorPremio": número decimal (ex: 15000.00). Converta expressões como "15 mil reais" para 15000.00.
            - "dataInicioVigencia" e "dataFimVigencia": formato ISO "yyyy-MM-dd". Se houver apenas mês/ano (ex: "mar/2026"), assuma o dia 01 ("2026-03-01").

            Texto: "{{textoBruto}}"
            """;

        var response = await _retryPolicy.ExecuteAsync(async () =>
            await _chatService.GetChatMessageContentAsync(prompt, cancellationToken: ct));

        if (string.IsNullOrWhiteSpace(response.Content))
            return null;

        var dto = JsonSerializer.Deserialize<ApoliceExtraidaDto>(
            response.Content,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        if (dto is null || string.IsNullOrWhiteSpace(dto.NumeroApolice))
            return null;

        return new Apolice
        {
            Id = Guid.NewGuid(),
            NumeroApolice = dto.NumeroApolice,
            CpfCnpjSegurado = dto.CpfCnpjSegurado,
            ValorPremio = dto.ValorPremio,
            DataInicioVigencia = DateTime.Parse(dto.DataInicioVigencia),
            DataFimVigencia = DateTime.Parse(dto.DataFimVigencia),
            MetodoIngestao = "AI_SemanticKernel",
            DataProcessamento = DateTime.UtcNow
        };
    }
}