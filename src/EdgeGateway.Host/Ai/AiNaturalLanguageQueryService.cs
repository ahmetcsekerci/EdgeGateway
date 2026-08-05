using System.Diagnostics;
using System.Text;
using System.Text.Json;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Ai;

/// <summary>
/// Phase 5.2 — Natural Language Tag Query Service.
///
/// Translates operator-written natural language questions into structured
/// database queries against the tag repository and telemetry store.
///
/// Supports two modes:
///   1. LLM-based — uses DeepSeek to parse the question and generate an
///      intent model (QueryIntent), then executes it.
///   2. Keyword/Regex fallback — deterministic pattern matching when the
///      LLM is unavailable.
///
/// Example queries:
///   "Show me all pumps that are running"
///   "What is the temperature in Zone 3?"
///   "List tags above 80% in the last hour"
///   "Find all alarms for Tank 1 today"
/// </summary>
public sealed class AiNaturalLanguageQueryService
{
    private readonly ISqliteConnectionFactory _db;
    private readonly ITagRepository _tagRepo;
    private readonly DeepSeekClient _deepSeek;
    private readonly ILogger<AiNaturalLanguageQueryService> _logger;

    public AiNaturalLanguageQueryService(
        ISqliteConnectionFactory db,
        ITagRepository tagRepo,
        DeepSeekClient deepSeek,
        ILogger<AiNaturalLanguageQueryService> logger)
    {
        _db = db;
        _tagRepo = tagRepo;
        _deepSeek = deepSeek;
        _logger = logger;
    }

    /// <summary>
    /// Parse a natural language question and execute the resulting query.
    /// </summary>
    public async Task<NlQueryResult> ExecuteAsync(
        string question,
        CancellationToken ct = default)
    {
        var started = Stopwatch.GetTimestamp();

        // Step 1: Build a tag context (names, ids, units) for the LLM or regex parser.
        var tags = await _tagRepo.GetAllAsync(ct);
        var tagList = tags.ToList();
        var tagContext = BuildTagContext(tagList);

        // Step 2: Parse intent — try LLM first, fall back to regex.
        QueryIntent intent;
        string engine;

        try
        {
            var llmResult = await TryParseWithLLMAsync(question, tagContext, ct);
            if (llmResult is not null)
            {
                intent = llmResult;
                engine = "deepseek";
            }
            else
            {
                intent = ParseWithRegex(question, tagList);
                engine = "regex";
            }
        }
        catch
        {
            intent = ParseWithRegex(question, tagList);
            engine = "regex";
        }

        // Step 3: Execute the resolved intent.
        var rows = await ExecuteIntentAsync(intent, tagList, ct);

        var elapsed = Stopwatch.GetElapsedTime(started);

        return new NlQueryResult
        {
            Question = question,
            InterpretedAs = intent.Description,
            Engine = engine,
            Rows = rows,
            RowCount = rows.Count,
            ElapsedMs = (long)elapsed.TotalMilliseconds,
        };
    }

    // ----------------------------------------------------------
    //  LLM-based parsing
    // ----------------------------------------------------------

    private async Task<QueryIntent?> TryParseWithLLMAsync(
        string question,
        string tagContext,
        CancellationToken ct)
    {
        if (!_deepSeek.IsConfigured) return null;

        var systemPrompt = """
            You are an industrial data query translator. You receive a natural-language
            question about plant tags and telemetry. Convert it into a structured JSON
            query intent. Return ONLY the JSON object, no extra text.

            Format:
            {
              "intent": "findTags|latestValue|historyStats|activeAlarms|searchByName",
              "description": "Brief restatement of what the operator asked",
              "filters": {
                "keyword": null,
                "protocol": null,
                "dataType": null,
                "unit": null,
                "minValue": null,
                "maxValue": null,
                "isRunning": null,
                "tagIds": null
              },
              "timeFilter": {
                "window": "last5m|lastHour|lastDay|today|all|null",
                "from": null,
                "to": null
              }
            }
            """;

        var userPrompt = $"AVAILABLE TAGS:\n{tagContext}\n\nQUESTION: {question}";

        // Use the existing DeepSeekClient via a reflection-free approach:
        // we send a layout-style prompt and extract JSON from the content.
        var result = await _deepSeek.GenerateLayoutAsync(
            [],
            "nlQuery",    // layoutType = special nlQuery mode
            userPrompt,   // focusMode = our custom user prompt
            systemPrompt, // pageTarget = our system prompt
            ct);

        if (!result.Success || string.IsNullOrWhiteSpace(result.Content))
            return null;

        // Extract JSON from the response.
        var json = ExtractJson(result.Content);
        if (json is null) return null;

        try
        {
            var intent = JsonSerializer.Deserialize<QueryIntent>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return intent;
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to deserialize LLM query intent from: {Json}", json);
            return null;
        }
    }

    private static string? ExtractJson(string content)
    {
        // Try to find JSON block in markdown or raw response.
        var start = content.IndexOf('{');
        if (start < 0) return null;

        // Find the matching closing brace by counting nesting.
        var depth = 0;
        for (int i = start; i < content.Length; i++)
        {
            if (content[i] == '{') depth++;
            else if (content[i] == '}')
            {
                depth--;
                if (depth == 0) return content[start..(i + 1)];
            }
        }

        return null;
    }

    // ----------------------------------------------------------
    //  Regex-based deterministic fallback
    // ----------------------------------------------------------

    private static QueryIntent ParseWithRegex(string question, List<TagDefinition> tags)
    {
        var q = question.ToLowerInvariant();

        // Detect specific tag references.
        var matchingTags = tags
            .Where(t => q.Contains(t.TagId.ToLowerInvariant())
                        || q.Contains(t.Name.ToLowerInvariant()))
            .Select(t => t.TagId)
            .ToList();

        // Intent classification via keyword matching.
        if (q.Contains("alarm") || q.Contains("fault") || q.Contains("arıza"))
        {
            return new QueryIntent
            {
                Intent = "activeAlarms",
                Description = "Active alarm events",
                Filters = new QueryFilters { TagIds = matchingTags.Count > 0 ? matchingTags : null },
            };
        }

        if (q.Contains("history") || q.Contains("trend") || q.Contains("geçmiş")
            || q.Contains("average") || q.Contains("ortalama") || q.Contains("min")
            || q.Contains("max"))
        {
            return new QueryIntent
            {
                Intent = "historyStats",
                Description = "Historical statistics",
                Filters = new QueryFilters { TagIds = matchingTags.Count > 0 ? matchingTags : null },
                TimeFilter = ResolveTimeWindow(q),
            };
        }

        if (q.Contains("latest") || q.Contains("current") || q.Contains("now")
            || q.Contains("anlık") || q.Contains("şimdi") || q.Contains("güncel"))
        {
            return new QueryIntent
            {
                Intent = "latestValue",
                Description = "Latest tag values",
                Filters = new QueryFilters { TagIds = matchingTags.Count > 0 ? matchingTags : null },
            };
        }

        // Running equipment detection.
        if (q.Contains("running") || q.Contains("çalışan") || q.Contains("active")
            || q.Contains("on"))
        {
            return new QueryIntent
            {
                Intent = "findTags",
                Description = "Running/active equipment",
                Filters = new QueryFilters
                {
                    Keyword = ExtractKeyword(q, tags),
                    IsRunning = true,
                    TagIds = matchingTags.Count > 0 ? matchingTags : null,
                },
            };
        }

        // Threshold detection: "above X", "below X", "> X"
        var threshold = ExtractThreshold(q);
        if (threshold.HasValue)
        {
            return new QueryIntent
            {
                Intent = "findTags",
                Description = $"Tags with value threshold: {threshold.Value.sign}{threshold.Value.value}{threshold.Value.unit}",
                Filters = new QueryFilters
                {
                    Keyword = ExtractKeyword(q, tags),
                    MinValue = threshold.Value.sign == ">" ? threshold.Value.value : null,
                    MaxValue = threshold.Value.sign == "<" ? threshold.Value.value : null,
                    Unit = threshold.Value.unit,
                    TagIds = matchingTags.Count > 0 ? matchingTags : null,
                },
            };
        }

        // Default: search by keyword from question.
        return new QueryIntent
        {
            Intent = "searchByName",
            Description = "Tag search",
            Filters = new QueryFilters
            {
                Keyword = ExtractKeyword(q, tags),
                TagIds = matchingTags.Count > 0 ? matchingTags : null,
            },
        };
    }

    // ----------------------------------------------------------
    //  Intent execution
    // ----------------------------------------------------------

    private async Task<List<Dictionary<string, object?>>> ExecuteIntentAsync(
        QueryIntent intent,
        List<TagDefinition> tags,
        CancellationToken ct)
    {
        var rows = new List<Dictionary<string, object?>>();

        // Determine which tags match the filters.
        var filteredTags = FilterTags(tags, intent.Filters);

        switch (intent.Intent)
        {
            case "findTags":
            case "searchByName":
                foreach (var tag in filteredTags)
                {
                    rows.Add(new Dictionary<string, object?>
                    {
                        ["tagId"] = tag.TagId,
                        ["name"] = tag.Name,
                        ["description"] = tag.Description,
                        ["unit"] = tag.Unit,
                        ["protocol"] = tag.Protocol,
                        ["dataType"] = tag.DataType,
                    });
                }

                break;

            case "latestValue":
                using (var conn = _db.CreateConnection())
                {
                    conn.Open();
                    foreach (var tag in filteredTags)
                    {
                        using var cmd = conn.CreateCommand();
                        cmd.CommandText = """
                            SELECT Value, Timestamp, Quality
                            FROM SensorData
                            WHERE TagId = @TagId
                            ORDER BY Timestamp DESC
                            LIMIT 1
                            """;
                        cmd.Parameters.AddWithValue("@TagId", tag.TagId);

                        using var reader = await cmd.ExecuteReaderAsync(ct);
                        if (await reader.ReadAsync(ct))
                        {
                            rows.Add(new Dictionary<string, object?>
                            {
                                ["tagId"] = tag.TagId,
                                ["name"] = tag.Name,
                                ["unit"] = tag.Unit,
                                ["value"] = reader.IsDBNull(0) ? null : reader.GetDouble(0),
                                ["timestamp"] = reader.IsDBNull(1) ? null : reader.GetString(1),
                                ["quality"] = reader.GetInt32(2),
                            });
                        }
                    }
                }

                break;

            case "historyStats":
                var (from, to) = ResolveTimeRange(intent.TimeFilter);
                using (var conn2 = _db.CreateConnection())
                {
                    conn2.Open();
                    foreach (var tag in filteredTags.Take(20)) // Limit for perf.
                    {
                        using var cmd = conn2.CreateCommand();
                        cmd.CommandText = """
                            SELECT
                                MIN(Value) AS MinVal,
                                MAX(Value) AS MaxVal,
                                AVG(Value) AS AvgVal,
                                COUNT(*) AS SampleCount
                            FROM SensorData
                            WHERE TagId = @TagId
                              AND Timestamp >= @From
                              AND Timestamp <= @To
                            """;
                        cmd.Parameters.AddWithValue("@TagId", tag.TagId);
                        cmd.Parameters.AddWithValue("@From", from.ToString("O"));
                        cmd.Parameters.AddWithValue("@To", to.ToString("O"));

                        using var reader = await cmd.ExecuteReaderAsync(ct);
                        if (await reader.ReadAsync(ct) && reader.GetInt64(3) > 0)
                        {
                            rows.Add(new Dictionary<string, object?>
                            {
                                ["tagId"] = tag.TagId,
                                ["name"] = tag.Name,
                                ["unit"] = tag.Unit,
                                ["min"] = reader.IsDBNull(0) ? null : reader.GetDouble(0),
                                ["max"] = reader.IsDBNull(1) ? null : reader.GetDouble(1),
                                ["avg"] = reader.IsDBNull(2) ? null : Math.Round(reader.GetDouble(2), 2),
                                ["sampleCount"] = reader.GetInt64(3),
                            });
                        }
                    }
                }

                break;

            case "activeAlarms":
                using (var conn3 = _db.CreateConnection())
                {
                    conn3.Open();
                    using var cmd = conn3.CreateCommand();
                    cmd.CommandText = """
                        SELECT Id, TagId, AlarmType, Severity, ThresholdValue,
                               TriggerValue, OccurredAt, State, EscalatedLevel
                        FROM ScadaAlarmEvents
                        WHERE State IN ('ActiveUnack', 'ActiveAck')
                        ORDER BY Severity DESC, OccurredAt DESC
                        LIMIT 200
                        """;

                    using var reader = await cmd.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        rows.Add(new Dictionary<string, object?>
                        {
                            ["id"] = reader.GetString(0),
                            ["tagId"] = reader.GetString(1),
                            ["alarmType"] = reader.GetString(2),
                            ["severity"] = reader.GetString(3),
                            ["thresholdValue"] = reader.GetDouble(4),
                            ["triggerValue"] = reader.GetDouble(5),
                            ["occurredAt"] = reader.GetString(6),
                            ["state"] = reader.GetString(7),
                            ["escalatedLevel"] = reader.GetInt32(8),
                        });
                    }
                }

                break;
        }

        return rows;
    }

    // ----------------------------------------------------------
    //  Helpers
    // ----------------------------------------------------------

    private static string BuildTagContext(List<TagDefinition> tags)
    {
        var sb = new StringBuilder();
        // Limit to avoid blowing context window.
        foreach (var t in tags.Take(100))
        {
            sb.Append(t.TagId).Append(" | ")
              .Append(t.Name).Append(" | ")
              .Append(t.Protocol).Append(" | ")
              .Append(t.DataType).Append(" | ")
              .Append(t.Unit).Append(" | ")
              .Append(t.Description ?? "")
              .AppendLine();
        }

        return sb.ToString();
    }

    private static List<TagDefinition> FilterTags(
        List<TagDefinition> tags,
        QueryFilters? filters)
    {
        if (filters is null) return tags;

        var result = tags.AsEnumerable();

        if (filters.TagIds is { Count: > 0 })
        {
            var idSet = filters.TagIds.ToHashSet(StringComparer.Ordinal);
            result = result.Where(t => idSet.Contains(t.TagId));
        }

        if (!string.IsNullOrWhiteSpace(filters.Keyword))
        {
            var kw = filters.Keyword.ToLowerInvariant();
            result = result.Where(t =>
                (t.Name ?? "").Contains(kw, StringComparison.OrdinalIgnoreCase)
                || (t.TagId ?? "").Contains(kw, StringComparison.OrdinalIgnoreCase)
                || (t.Description ?? "").Contains(kw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filters.Protocol))
        {
            var proto = filters.Protocol.ToLowerInvariant();
            result = result.Where(t => t.Protocol.Equals(proto, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filters.DataType))
        {
            var dt = filters.DataType.ToLowerInvariant();
            result = result.Where(t => t.DataType.Equals(dt, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filters.Unit))
        {
            var u = filters.Unit.ToLowerInvariant();
            result = result.Where(t =>
                (t.Unit ?? "").Equals(u, StringComparison.OrdinalIgnoreCase));
        }

        return result.ToList();
    }

    private static TimeFilter? ResolveTimeWindow(string question)
    {
        var q = question.ToLowerInvariant();

        if (q.Contains("last 5") || q.Contains("son 5") || q.Contains("5 min")) return new TimeFilter { Window = "last5m" };
        if (q.Contains("last hour") || q.Contains("son saat") || q.Contains("1 hour")) return new TimeFilter { Window = "lastHour" };
        if (q.Contains("last day") || q.Contains("son 24") || q.Contains("last 24")) return new TimeFilter { Window = "lastDay" };
        if (q.Contains("today") || q.Contains("bugün")) return new TimeFilter { Window = "today" };

        return null;
    }

    private static (DateTimeOffset from, DateTimeOffset to) ResolveTimeRange(TimeFilter? tf)
    {
        var now = DateTimeOffset.UtcNow;
        if (tf is null) return (now.AddHours(-1), now);

        return tf.Window switch
        {
            "last5m" => (now.AddMinutes(-5), now),
            "lastHour" => (now.AddHours(-1), now),
            "lastDay" => (now.AddDays(-1), now),
            "today" => (now.Date, now),
            _ => (now.AddHours(-1), now),
        };
    }

    private static string? ExtractKeyword(string question, List<TagDefinition> tags)
    {
        var words = question.Split([' ', ',', '.', '?', '!'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var word in words)
        {
            if (word.Length < 3) continue;
            if (tags.Any(t =>
                t.Name.Contains(word, StringComparison.OrdinalIgnoreCase)
                || (t.Description ?? "").Contains(word, StringComparison.OrdinalIgnoreCase)))
            {
                return word;
            }
        }

        return null;
    }

    private static (string sign, double value, string? unit)? ExtractThreshold(string question)
    {
        var regex = ThresholdRegex();
        foreach (System.Text.RegularExpressions.Match match in regex.Matches(question))
        {
            var matched = match.Value;
            var sign = matched.Contains("above") || matched.Contains('>') || matched.Contains("over") ? ">" : "<";
            var numPart = System.Text.RegularExpressions.Regex.Match(matched, @"[\d.]+");
            if (numPart.Success && double.TryParse(numPart.Value,
                    System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var val))
            {
                string? unit = null;
                if (matched.Contains('%')) unit = "%";
                else if (matched.Contains("°C") || matched.Contains("°c")) unit = "°C";
                else if (matched.Contains("bar")) unit = "bar";
                else if (matched.Contains("kW")) unit = "kW";
                return (sign, val, unit);
            }
        }

        return null;
    }

    private static readonly Lazy<System.Text.RegularExpressions.Regex> _thresholdRegex = new(() =>
        new System.Text.RegularExpressions.Regex(
            @"(above|below|over|under|>\s*|<\s*)\s*[\d.]+\s*(%|°C|°c|bar|kW|A|V)?",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled));

    private static System.Text.RegularExpressions.Regex ThresholdRegex() => _thresholdRegex.Value;
}

/// <summary>Parsed intent from natural language query.</summary>
public sealed class QueryIntent
{
    public string Intent { get; set; } = "searchByName";
    public string Description { get; set; } = string.Empty;
    public QueryFilters? Filters { get; set; }
    public TimeFilter? TimeFilter { get; set; }
}

/// <summary>Filters extracted from the natural language question.</summary>
public sealed class QueryFilters
{
    public string? Keyword { get; set; }
    public string? Protocol { get; set; }
    public string? DataType { get; set; }
    public string? Unit { get; set; }
    public double? MinValue { get; set; }
    public double? MaxValue { get; set; }
    public bool? IsRunning { get; set; }
    public List<string>? TagIds { get; set; }
}

/// <summary>Time window specification from the query.</summary>
public sealed class TimeFilter
{
    public string? Window { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
}

/// <summary>Result of executing a natural language query.</summary>
public sealed class NlQueryResult
{
    public string Question { get; init; } = string.Empty;
    public string InterpretedAs { get; init; } = string.Empty;
    public string Engine { get; init; } = "regex";
    public List<Dictionary<string, object?>> Rows { get; init; } = new();
    public int RowCount { get; init; }
    public long ElapsedMs { get; init; }
}