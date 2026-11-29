using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;
using Microsoft.Extensions.Options;

namespace NorthPole.Architecture;

public sealed class SafetyGate(HttpClient http, TokenCredential credential, IOptions<ArchitectureOptions> options)
{
    public async Task<SafetyVerdict> AnalyzeAsync(string untrustedLetter, CancellationToken ct)
    {
        var shield = await CallAsync("shieldPrompt", new { userPrompt = untrustedLetter, documents = Array.Empty<string>() }, ct);
        using (shield)
        {
            if (shield.RootElement.GetProperty("userPromptAnalysis").GetProperty("attackDetected").GetBoolean())
                return new(false, true, 0);
        }
        using var harms = await CallAsync("analyze", new { text = untrustedLetter, outputType = "FourSeverityLevels" }, ct);
        var maximum = harms.RootElement.GetProperty("categoriesAnalysis").EnumerateArray()
            .Max(category => category.GetProperty("severity").GetInt32());
        return new(maximum < 4, false, maximum);
    }

    private async Task<JsonDocument> CallAsync(string operation, object body, CancellationToken ct)
    {
        var token = await credential.GetTokenAsync(new TokenRequestContext(["https://cognitiveservices.azure.com/.default"]), ct);
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"{options.Value.SafetyEndpoint.TrimEnd('/')}/contentsafety/text:{operation}?api-version=2024-09-01");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }
}
