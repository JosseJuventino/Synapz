using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace Synapz.Bot.Services;

// Tipo de cambio USD → MXN. Frankfurter (BCE) y, si falla, ExchangeRate-API. Se guarda seis horas.
public sealed class ExchangeRates(IHttpClientFactory clients, ILogger<ExchangeRates> log)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private decimal? rate;
    private DateTimeOffset expires;

    public async Task<decimal?> PesosAsync(CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        try
        {
            if (rate != null && expires > DateTimeOffset.UtcNow) return rate;
            using var http = clients.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(6);
            foreach (var url in new[] {
                "https://api.frankfurter.dev/v1/latest?base=USD&symbols=MXN",
                "https://open.er-api.com/v6/latest/USD" })
            {
                try
                {
                    var data = await http.GetFromJsonAsync<JsonElement>(url, token);
                    var value = data.GetProperty("rates").GetProperty("MXN").GetDecimal();
                    if (value is <= 5 or >= 100) continue;
                    expires = DateTimeOffset.UtcNow.AddHours(6);
                    return rate = value;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                    or KeyNotFoundException or InvalidOperationException)
                {
                    log.LogWarning("No se pudo leer el tipo de cambio de {Host}", new Uri(url).Host);
                }
            }
            // Si ambas fuentes fallan se reintenta en diez minutos y se conserva el último valor conocido.
            expires = DateTimeOffset.UtcNow.AddMinutes(10);
            return rate;
        }
        finally { gate.Release(); }
    }

    public static string Pesos(decimal usd, decimal rate) =>
        "$" + (usd * rate).ToString("N2", CultureInfo.InvariantCulture) + " MXN";
}
