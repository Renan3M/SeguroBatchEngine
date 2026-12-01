using System.Text.Json.Serialization;

namespace SeguroBatchEngine.Worker.Models;

public sealed class ApoliceExtraidaDto
{
    [JsonPropertyName("numeroApolice")]
    public string NumeroApolice { get; set; } = string.Empty;

    [JsonPropertyName("cpfCnpjSegurado")]
    public string CpfCnpjSegurado { get; set; } = string.Empty;

    [JsonPropertyName("valorPremio")]
    public decimal ValorPremio { get; set; }

    [JsonPropertyName("dataInicioVigencia")]
    public string DataInicioVigencia { get; set; } = string.Empty;

    [JsonPropertyName("dataFimVigencia")]
    public string DataFimVigencia { get; set; } = string.Empty;
}