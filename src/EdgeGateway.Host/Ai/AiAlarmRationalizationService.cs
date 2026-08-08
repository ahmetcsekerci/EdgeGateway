using System.Text;
using System.Text.Json;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Ai;

/// <summary>
/// Phase 5.3 — AI Alarm Rationalization (Alarm Flood Analysis).
///
/// During storm/shutdown conditions, hundreds of alarms can fire in rapid
/// succession. This service clusters alarm bursts and provides root-cause
/// analysis using either LLM reasoning or statistical correlation heuristics.
///
/// Outputs a structured report with:
///   - Likely root cause tag(s)
///   - Cascading secondary alarms grouped under the root
///   - Incident severity score (1-10)
///   - Recommended operator actions
/// </summary>
public sealed class AiAlarmRationalizationService
{
    private readonly ISqliteConnectionFactory _db;
    private readonly DeepSeekClient _deepSeek;
    private readonly ILogger<AiAlarmRationalizationService> _logger;

    public AiAlarmRationalizationService(
        ISqliteConnectionFactory db,
        DeepSeekClient deepSeek,
        ILogger<AiAlarmRationalizationService> logger)
    {
        _db = db;
        _deepSeek = deepSeek;
        _logger = logger;
    }

    /// <summary>
    /// Analyze alarms in the last N minutes and produce a rationalization report.
    /// </summary>
    public async Task<AlarmRationalizationReport> AnalyzeRecentAsync(
        int windowMinutes = 15,
        CancellationToken ct = default)
    {
        var since = DateTimeOffset.UtcNow.AddMinutes(-windowMinutes);
        var events = await LoadRecentAlarmsAsync(since, ct);

        if (events.Count == 0)
        {
            return new AlarmRationalizationReport
            {
                Title = "No recent alarms",
                TotalEvents = 0,
                WindowMinutes = windowMinutes,
                Conclusion = "No alarm activity detected in the selected window.",
            };
        }

        if (events.Count <= 3)
        {
            return BuildSimpleReport(events, windowMinutes);
        }

        // Try LLM, fall back to heuristic.
        var (usedLLM, clusters) = await BuildClustersAsync(events, ct);

        return BuildRationalizedReport(events, clusters, windowMinutes, usedLLM);
    }

    // -----------------------------------------------------------------
    //  Data loading
    // -----------------------------------------------------------------

    private async Task<List<AlarmEventEntry>> LoadRecentAlarmsAsync(
        DateTimeOffset since, CancellationToken ct)
    {
        var events = new List<AlarmEventEntry>();

        using var conn = _db.CreateConnection();
        conn.Open();

        using var cmd = conn.CreateCommand();
        // Gerçek şema: alarm_events (id INTEGER, tag_id, alarm_type, severity,
        // threshold_value, value_at_trigger, triggered_at, state). triggered_at ISO-8601.
        cmd.CommandText = """
            SELECT id, tag_id, alarm_type, severity, threshold_value,
                   value_at_trigger, triggered_at, state
            FROM alarm_events
            WHERE triggered_at >= @Since
            ORDER BY triggered_at DESC
            LIMIT 500
            """;
        var param = cmd.CreateParameter();
        param.ParameterName = "@Since";
        param.Value = since.ToString("O");
        cmd.Parameters.Add(param);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            events.Add(new AlarmEventEntry
            {
                Id = reader.GetInt64(0).ToString(),
                TagId = reader.GetString(1),
                AlarmType = reader.GetString(2),
                Severity = reader.GetString(3),
                ThresholdValue = reader.GetDouble(4),
                TriggerValue = reader.GetDouble(5),
                OccurredAt = DateTimeOffset.Parse(reader.GetString(6)),
                State = reader.GetString(7),
                EscalatedLevel = 0,
            });
        }

        return events;
    }

    // -----------------------------------------------------------------
    //  Simple report (≤3 alarms)
    // -----------------------------------------------------------------

    private static AlarmRationalizationReport BuildSimpleReport(
        List<AlarmEventEntry> events, int windowMinutes)
    {
        var clusters = new List<AlarmCluster>
        {
            new()
            {
                RootTagId = events[0].TagId,
                RootAlarmId = events[0].Id,
                Cause = "Direct alarm trigger — no cascading events detected.",
                SeverityScore = ScoreSeverity(events[0].Severity),
                RelatedTagIds = events.Select(e => e.TagId).Distinct().ToList(),
                Events = events,
            },
        };

        return new AlarmRationalizationReport
        {
            Title = "Alarm Summary",
            TotalEvents = events.Count,
            WindowMinutes = windowMinutes,
            Clusters = clusters,
            Conclusion = GetConclusion(clusters),
            Engine = "heuristic",
        };
    }

    // -----------------------------------------------------------------
    //  Full analysis — try LLM then fall back to heuristic clustering
    // -----------------------------------------------------------------

    private async Task<(bool usedLLM, List<AlarmCluster> clusters)> BuildClustersAsync(
        List<AlarmEventEntry> events, CancellationToken ct)
    {
        if (_deepSeek.IsConfigured)
        {
            try
            {
                var llmResult = await TryLLMRationalizationAsync(events, ct);
                if (llmResult is { Count: > 0 })
                    return (true, llmResult);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "LLM alarm rationalization failed, falling back to heuristics.");
            }
        }

        return (false, HeuristicCluster(events));
    }

    private async Task<List<AlarmCluster>?> TryLLMRationalizationAsync(
        List<AlarmEventEntry> events, CancellationToken ct)
    {
        // Build a compact alarm summary for the LLM.
        var sb = new StringBuilder();
        sb.AppendLine("ALARM EVENTS (most recent first):");
        foreach (var e in events.Take(50)) // Limit to avoid blowing context.
        {
            sb.Append(e.OccurredAt.ToString("HH:mm:ss")).Append(" | ")
              .Append(e.TagId).Append(" | ")
              .Append(e.AlarmType).Append(" | ")
              .Append(e.Severity).Append(" | ")
              .Append("threshold=").Append(e.ThresholdValue)
              .Append(", value=").Append(e.TriggerValue)
              .AppendLine();
        }

        var systemPrompt = """
            You are an industrial alarm rationalization expert. Analyze the provided
            alarm events and identify the root cause. Group cascading secondary alarms
            under their primary cause. Return ONLY a JSON object, no markdown.

            {
              "clusters": [
                {
                  "rootTagId": "TAG-123",
                  "rootAlarmId": "alarm-guid",
                  "cause": "Brief root cause description",
                  "severityScore": 7,
                  "recommendedActions": ["Action 1", "Action 2"],
                  "relatedTagIds": ["TAG-123", "TAG-456"],
                  "alarmIds": ["alarm-guid-1", "alarm-guid-2"]
                }
              ],
              "overallConclusion": "Summary of the situation"
            }
            """;

        var result = await _deepSeek.AnalyzeAlarmsAsync(sb.ToString(), systemPrompt, ct);

        if (!result.Success || string.IsNullOrWhiteSpace(result.Content))
            return null;

        var json = ExtractJson(result.Content);
        if (json is null) return null;

        try
        {
            var parsed = JsonSerializer.Deserialize<LlmRationalizationResult>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (parsed?.Clusters is null || parsed.Clusters.Count == 0)
                return null;

            return parsed.Clusters.Select(c => new AlarmCluster
            {
                RootTagId = c.RootTagId ?? "unknown",
                RootAlarmId = c.RootAlarmId ?? string.Empty,
                Cause = c.Cause ?? "No cause identified",
                SeverityScore = Math.Clamp(c.SeverityScore, 1, 10),
                RecommendedActions = c.RecommendedActions ?? new List<string>(),
                RelatedTagIds = c.RelatedTagIds ?? new List<string>(),
                Events = events
                    .Where(e => c.AlarmIds?.Contains(e.Id) == true)
                    .ToList(),
            }).ToList();
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to parse LLM rationalization result.");
            return null;
        }
    }

    // -----------------------------------------------------------------
    //  Heuristic clustering fallback
    // -----------------------------------------------------------------

    private static List<AlarmCluster> HeuristicCluster(List<AlarmEventEntry> events)
    {
        // Cluster by time proximity: alarm bursts within 30 seconds.
        var clustered = new List<AlarmCluster>();
        var remaining = events.OrderBy(e => e.OccurredAt).ToList();

        while (remaining.Count > 0)
        {
            var seed = remaining[0];
            var window = seed.OccurredAt.AddSeconds(30);

            var group = remaining.Where(e => e.OccurredAt >= seed.OccurredAt && e.OccurredAt <= window).ToList();
            remaining.RemoveAll(e => group.Contains(e));

            // Root = highest severity alarm first, breaking ties with earliest time.
            var root = group
                .OrderByDescending(e => SeverityWeight(e.Severity))
                .ThenBy(e => e.OccurredAt)
                .First();

            // If there's a tag that appears most frequently in the group, it's
            // likely the true source.
            var freqTag = group
                .GroupBy(e => e.TagId)
                .OrderByDescending(g => g.Count())
                .First();

            clustered.Add(new AlarmCluster
            {
                RootTagId = freqTag.Key,
                RootAlarmId = root.Id,
                Cause = group.Count == 1
                    ? $"Isolated {root.AlarmType} alarm on {root.TagId}"
                    : $"Alarm burst ({group.Count} events) — probable root: {freqTag.Key} ({root.AlarmType})",
                SeverityScore = ScoreSeverity(root.Severity),
                RecommendedActions = SuggestActions(group),
                RelatedTagIds = group.Select(e => e.TagId).Distinct().ToList(),
                Events = group,
            });
        }

        return clustered;
    }

    private static int SeverityWeight(string severity) => severity switch
    {
        "Critical" => 4,
        "High" => 3,
        "Medium" => 2,
        "Low" => 1,
        _ => 0,
    };

    private static int ScoreSeverity(string severity) => severity switch
    {
        "Critical" => 10,
        "High" => 7,
        "Medium" => 5,
        "Low" => 3,
        _ => 1,
    };

    private static List<string> SuggestActions(List<AlarmEventEntry> group)
    {
        var actions = new List<string>();
        var hasCritical = group.Any(e => e.Severity == "Critical");
        var hasHigh = group.Any(e => e.Severity == "High");
        var types = group.Select(e => e.AlarmType).Distinct().ToList();

        if (hasCritical)
            actions.Add("IMMEDIATE: Dispatch response team to affected area.");
        if (hasHigh)
            actions.Add("Review process parameters and check equipment status.");
        if (types.Contains("HighHigh") || types.Contains("LowLow"))
            actions.Add("Consider manual override or emergency shutdown protocol.");
        if (types.Contains("Deviation"))
            actions.Add("Investigate process drift — potential sensor calibration issue.");
        if (group.Count > 10)
            actions.Add("Alarm flood detected — enable flood suppression and focus on root cause.");
        if (actions.Count == 0)
            actions.Add("Monitor and acknowledge. No immediate action required.");

        // Deduplicate.
        return actions.Distinct().Take(5).ToList();
    }

    // -----------------------------------------------------------------
    //  Final report assembly
    // -----------------------------------------------------------------

    private static AlarmRationalizationReport BuildRationalizedReport(
        List<AlarmEventEntry> allEvents,
        List<AlarmCluster> clusters,
        int windowMinutes,
        bool usedLLM)
    {
        return new AlarmRationalizationReport
        {
            Title = usedLLM ? "AI-Powered Alarm Rationalization" : "Heuristic Alarm Analysis",
            TotalEvents = allEvents.Count,
            WindowMinutes = windowMinutes,
            Clusters = clusters,
            Conclusion = GetConclusion(clusters),
            Engine = usedLLM ? "deepseek" : "heuristic",
            GeneratedAt = DateTimeOffset.UtcNow,
        };
    }

    private static string GetConclusion(List<AlarmCluster> clusters)
    {
        if (clusters.Count == 0)
            return "No alarm clusters to analyze.";

        var critical = clusters.Count(c => c.SeverityScore >= 7);
        var total = clusters.Sum(c => c.Events.Count);

        return $"Identified {clusters.Count} alarm cluster(s) ({critical} critical) from {total} total events. " +
               $"Primary root: {clusters[0].RootTagId} — {clusters[0].Cause}";
    }

    // -----------------------------------------------------------------
    //  JSON extraction helper
    // -----------------------------------------------------------------

    private static string? ExtractJson(string content)
    {
        var start = content.IndexOf('{');
        if (start < 0) return null;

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
}

// ---------------------------------------------------------------------
//  Supporting types
// ---------------------------------------------------------------------

/// <summary>Alarm event loaded from the database.</summary>
public sealed class AlarmEventEntry
{
    public string Id { get; set; } = string.Empty;
    public string TagId { get; set; } = string.Empty;
    public string AlarmType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public double ThresholdValue { get; set; }
    public double TriggerValue { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string State { get; set; } = string.Empty;
    public int EscalatedLevel { get; set; }
}

/// <summary>A cluster of related alarms with root cause analysis.</summary>
public sealed class AlarmCluster
{
    public string RootTagId { get; set; } = string.Empty;
    public string RootAlarmId { get; set; } = string.Empty;
    public string Cause { get; set; } = string.Empty;
    public int SeverityScore { get; set; } = 1;
    public List<string> RecommendedActions { get; set; } = new();
    public List<string> RelatedTagIds { get; set; } = new();
    public List<AlarmEventEntry> Events { get; set; } = new();
}

/// <summary>Full alarm rationalization report.</summary>
public sealed class AlarmRationalizationReport
{
    public string Title { get; set; } = string.Empty;
    public int TotalEvents { get; set; }
    public int WindowMinutes { get; set; }
    public List<AlarmCluster>? Clusters { get; set; }
    public string Conclusion { get; set; } = string.Empty;
    public string Engine { get; set; } = "heuristic";
    public DateTimeOffset GeneratedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>LLM response model for alarm rationalization (private).</summary>
file sealed class LlmRationalizationResult
{
    public List<LlmRationalizationCluster>? Clusters { get; set; }
    public string? OverallConclusion { get; set; }
}

file sealed class LlmRationalizationCluster
{
    public string? RootTagId { get; set; }
    public string? RootAlarmId { get; set; }
    public string? Cause { get; set; }
    public int SeverityScore { get; set; } = 1;
    public List<string>? RecommendedActions { get; set; }
    public List<string>? RelatedTagIds { get; set; }
    public List<string>? AlarmIds { get; set; }
}