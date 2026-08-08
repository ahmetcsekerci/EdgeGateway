using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Ai;

/// <summary>DeepSeek / OpenAI uyumlu sohbet tamamlama yapılandırması.</summary>
public sealed class DeepSeekOptions
{
    public const string SectionName = "DeepSeek";

    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.deepseek.com";
    public string Model { get; set; } = "deepseek-chat";

    /// <summary>İstek zaman aşımı (saniye).</summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>Anahtar tanımlı mı? Değilse sezgisel motor kullanılır.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}

/// <summary>LLM çağrısının ham sonucu.</summary>
public sealed class LlmResult
{
    public bool Success { get; init; }
    public string? Content { get; init; }
    public string? Error { get; init; }
    public string? Model { get; init; }
}

/// <summary>
/// DeepSeek sohbet tamamlama istemcisi (OpenAI uyumlu <c>/chat/completions</c>).
///
/// GÜVENLİK NOTLARI:
///  • API anahtarı yalnızca Authorization başlığında kullanılır; loglanmaz,
///    hata mesajlarına konmaz ve API yanıtlarında dönmez.
///  • Modelin ürettiği JSON GÜVENİLMEZ kabul edilir; <see cref="AiLayoutValidator"/>
///    tarafından şemaya ve gerçek etiket listesine karşı doğrulanmadan kullanılmaz.
/// </summary>
public sealed class DeepSeekClient
{
    private readonly HttpClient _http;
    private readonly DeepSeekOptions _options;
    private readonly ILogger<DeepSeekClient> _logger;

    public DeepSeekClient(HttpClient http, DeepSeekOptions options, ILogger<DeepSeekClient> logger)
    {
        _http = http;
        _options = options;
        _logger = logger;
    }

    public bool IsConfigured => _options.IsConfigured;
    public string ModelName => _options.Model;

    /// <summary>
    /// Etiket listesinden düzen JSON'u üretmesi için modeli çağırır.
    /// Ağ/kimlik/biçim hatalarında istisna fırlatmaz — <see cref="LlmResult"/> döner.
    /// </summary>
    public async Task<LlmResult> GenerateLayoutAsync(
        IReadOnlyList<ClassifiedTag> tags,
        string layoutType,
        string focusMode,
        string pageTarget,
        CancellationToken ct = default)
    {
        if (!_options.IsConfigured)
        {
            return new LlmResult { Success = false, Error = "DeepSeek API anahtarı yapılandırılmamış." };
        }

        _logger.LogInformation(
            "DeepSeek API Key detected. Executing live DeepSeek V4 layout generation " +
            "(model: {Model}, tags: {TagCount})...",
            _options.Model, tags.Count);

        var messages = new List<ChatMessage>
        {
            new() { Role = "system", Content = AiPrompts.SystemPrompt },
            new()
            {
                Role = "user",
                Content = AiPrompts.BuildUserPrompt(tags, layoutType, focusMode, pageTarget),
            },
        };

        return await CompleteChatAsync(messages, jsonMode: true, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Alarm anlık görüntüsünü LLM'e gönderip kök-neden / bastırma / kurtarma JSON'u
    /// üretmesini ister (Phase 4 — Alarm Rationalization). Ağ/kimlik/biçim hatalarında
    /// istisna fırlatmaz — <see cref="LlmResult"/> döner.
    /// </summary>
    public Task<LlmResult> AnalyzeAlarmsAsync(
        string alarmSummary, string systemPrompt, CancellationToken ct = default)
    {
        if (!_options.IsConfigured)
        {
            return Task.FromResult(new LlmResult { Success = false, Error = "DeepSeek API anahtarı yapılandırılmamış." });
        }

        _logger.LogInformation(
            "DeepSeek alarm rationalization çağrısı yürütülüyor (model: {Model}).", _options.Model);

        var messages = new List<ChatMessage>
        {
            new() { Role = "system", Content = systemPrompt },
            new() { Role = "user", Content = alarmSummary },
        };

        return CompleteChatAsync(messages, jsonMode: true, ct);
    }

    /// <summary>
    /// Serbest-metin özet üretir (JSON modu KAPALI) — anomali açıklaması gibi anlatısal
    /// çıktılar için (Phase 4 — Anomaly explanation).
    /// </summary>
    public Task<LlmResult> SummarizeAsync(
        string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        if (!_options.IsConfigured)
        {
            return Task.FromResult(new LlmResult { Success = false, Error = "DeepSeek API anahtarı yapılandırılmamış." });
        }

        var messages = new List<ChatMessage>
        {
            new() { Role = "system", Content = systemPrompt },
            new() { Role = "user", Content = userPrompt },
        };

        return CompleteChatAsync(messages, jsonMode: false, ct);
    }

    /// <summary>
    /// Paylaşılan OpenAI-uyumlu /chat/completions çağrısı. Anahtar yalnızca
    /// Authorization başlığında kullanılır; hata gövdeleri redakte edilir.
    /// </summary>
    private async Task<LlmResult> CompleteChatAsync(
        List<ChatMessage> messages, bool jsonMode, CancellationToken ct)
    {
        try
        {
            var payload = new ChatRequest
            {
                Model = _options.Model,
                Temperature = 0.2, // Analiz yaratıcılık değil tutarlılık ister.
                ResponseFormat = jsonMode ? new ResponseFormat { Type = "json_object" } : null,
                Messages = messages,
            };

            var json = JsonSerializer.Serialize(payload, AiJsonContext.Default.ChatRequest);

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"{_options.BaseUrl.TrimEnd('/')}/chat/completions");
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {_options.ApiKey}");
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.TimeoutSeconds, 5, 300)));

            using var response = await _http.SendAsync(request, cts.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                // Gövde anahtar içermez; yine de kısaltarak logla.
                _logger.LogWarning(
                    "DeepSeek çağrısı başarısız: HTTP {Status} — {Body}",
                    (int)response.StatusCode, Redact(Truncate(body, 300)));

                return new LlmResult
                {
                    Success = false,
                    Error = $"LLM HTTP {(int)response.StatusCode}: {Redact(Truncate(body, 200))}",
                };
            }

            var parsed = JsonSerializer.Deserialize(body, AiJsonContext.Default.ChatResponse);
            var content = parsed?.Choices?.FirstOrDefault()?.Message?.Content;

            if (string.IsNullOrWhiteSpace(content))
            {
                return new LlmResult { Success = false, Error = "LLM boş yanıt döndürdü." };
            }

            return new LlmResult { Success = true, Content = content, Model = parsed?.Model ?? _options.Model };
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new LlmResult { Success = false, Error = $"LLM zaman aşımı ({_options.TimeoutSeconds}s)." };
        }
        catch (HttpRequestException ex)
        {
            // Ağ erişimi yoksa (kapalı kenar cihaz) buraya düşer — normal bir durumdur.
            return new LlmResult { Success = false, Error = $"LLM erişilemedi: {Redact(ex.Message)}" };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DeepSeek çağrısında beklenmeyen hata.");
            return new LlmResult { Success = false, Error = Redact(ex.Message) };
        }
    }

    private static string Truncate(string? s, int max) =>
        string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s[..max] + "…");

    /// <summary>
    /// Sağlayıcı hata gövdesinden API anahtarını temizler.
    /// DeepSeek anahtarı kendisi maskeler, ancak başka bir OpenAI uyumlu
    /// sağlayıcı anahtarı düz metin yankılayabilir; bu metin UI'ya ve loglara
    /// gittiği için savunma amaçlı burada da redakte edilir.
    /// </summary>
    private string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (string.IsNullOrEmpty(_options.ApiKey)) return text;

        var redacted = text.Replace(_options.ApiKey, "***REDACTED***", StringComparison.Ordinal);

        // Anahtarın son parçası da sızabilir (ör. "...key: abc123").
        if (_options.ApiKey.Length > 8)
        {
            redacted = redacted.Replace(_options.ApiKey[^8..], "***", StringComparison.Ordinal);
        }

        return redacted;
    }
}

// --------------------------------------------------------- kablo formatları

public sealed class ChatMessage
{
    [JsonPropertyName("role")] public string Role { get; set; } = "user";
    [JsonPropertyName("content")] public string Content { get; set; } = string.Empty;
}

public sealed class ResponseFormat
{
    [JsonPropertyName("type")] public string Type { get; set; } = "json_object";
}

public sealed class ChatRequest
{
    [JsonPropertyName("model")] public string Model { get; set; } = string.Empty;
    [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; set; } = new();
    [JsonPropertyName("temperature")] public double Temperature { get; set; } = 0.2;

    [JsonPropertyName("response_format")]
    public ResponseFormat? ResponseFormat { get; set; }
}

public sealed class ChatChoiceMessage
{
    [JsonPropertyName("content")] public string? Content { get; set; }
}

public sealed class ChatChoice
{
    [JsonPropertyName("message")] public ChatChoiceMessage? Message { get; set; }
}

public sealed class ChatResponse
{
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("choices")] public List<ChatChoice>? Choices { get; set; }
}

/// <summary>LLM kablo formatları için AOT-güvenli JSON bağlamı.</summary>
[JsonSerializable(typeof(ChatRequest))]
[JsonSerializable(typeof(ChatResponse))]
[JsonSerializable(typeof(LlmLayoutDocument))]
[JsonSerializable(typeof(LayoutDocumentDto))]
public sealed partial class AiJsonContext : JsonSerializerContext;

// ------------------------------------------- modelin döndürdüğü ham şema

/// <summary>Modelin ürettiği ham widget (GÜVENİLMEZ — doğrulanmalı).</summary>
public sealed class LlmWidget
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
    [JsonPropertyName("w")] public double W { get; set; }
    [JsonPropertyName("h")] public double H { get; set; }
    [JsonPropertyName("color")] public string? Color { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    [JsonPropertyName("min")] public double? Min { get; set; }
    [JsonPropertyName("max")] public double? Max { get; set; }

    /// <summary>{"fillLevel": "ns=3;s=X"} gibi serbest anahtarlı bağlama sözlüğü.</summary>
    [JsonPropertyName("bindings")] public Dictionary<string, string>? Bindings { get; set; }

    /// <summary>Çoklu etiket widget'ları için.</summary>
    [JsonPropertyName("tagIds")] public List<string>? TagIds { get; set; }
}

public sealed class LlmPage
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("widgets")] public List<LlmWidget>? Widgets { get; set; }
}

public sealed class LlmLayoutDocument
{
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("pages")] public List<LlmPage>? Pages { get; set; }
}
