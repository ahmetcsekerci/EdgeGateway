using System.Globalization;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EdgeGateway.Host.Reporting;

/// <summary>DI registration kept in-module so host integration is two explicit calls.</summary>
public static class ReportingServiceCollectionExtensions
{
    public static IServiceCollection AddReporting(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var options = LoadOptions(configuration);
        services.AddSingleton(options);
        services.AddSingleton(environment);
        services.TryAddSingleton<IReportExecutionGate, AlwaysActiveReportExecutionGate>();
        services.AddSingleton<ReportRequestValidator>();
        services.AddSingleton<ReportingRepository>();
        services.AddSingleton<ReportDataService>();
        services.AddSingleton<ReportArtifactStore>();
        services.AddSingleton<ReportArtifactRenderer>();
        services.AddSingleton<ReportGenerationService>();
        services.AddSingleton<ReportSchedulerService>();
        services.AddHostedService(provider => provider.GetRequiredService<ReportSchedulerService>());
        return services;
    }

    private static ReportingOptions LoadOptions(IConfiguration configuration)
    {
        var prefix = ReportingOptions.SectionName + ":";
        var options = new ReportingOptions();

        SetString(configuration[prefix + nameof(ReportingOptions.ReportsDirectory)],
            value => options.ReportsDirectory = value);
        SetString(configuration[prefix + nameof(ReportingOptions.QuestPdfLicense)],
            value => options.QuestPdfLicense = value);
        SetString(configuration[prefix + nameof(ReportingOptions.EmailSubjectPrefix)],
            value => options.EmailSubjectPrefix = value);

        SetInt(configuration[prefix + nameof(ReportingOptions.SchedulerPollSeconds)],
            1, 300, value => options.SchedulerPollSeconds = value);
        SetInt(configuration[prefix + nameof(ReportingOptions.ClaimLeaseMinutes)],
            1, 24 * 60, value => options.ClaimLeaseMinutes = value);
        SetInt(configuration[prefix + nameof(ReportingOptions.MaxConcurrentGenerations)],
            1, 8, value => options.MaxConcurrentGenerations = value);
        SetInt(configuration[prefix + nameof(ReportingOptions.MaxSensorSeries)],
            1, 500, value => options.MaxSensorSeries = value);
        SetInt(configuration[prefix + nameof(ReportingOptions.MaxAlarmRows)],
            1, 1000, value => options.MaxAlarmRows = value);

        var maxWindow = configuration[prefix + nameof(ReportingOptions.MaxWindowHours)];
        if (double.TryParse(maxWindow, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedWindow)
            && double.IsFinite(parsedWindow) && parsedWindow >= 1 && parsedWindow <= 24 * 366)
        {
            options.MaxWindowHours = parsedWindow;
        }

        return options;
    }

    private static void SetString(string? raw, Action<string> setter)
    {
        if (!string.IsNullOrWhiteSpace(raw)) setter(raw.Trim());
    }

    private static void SetInt(string? raw, int minimum, int maximum, Action<int> setter)
    {
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            && value >= minimum && value <= maximum)
        {
            setter(value);
        }
    }
}
