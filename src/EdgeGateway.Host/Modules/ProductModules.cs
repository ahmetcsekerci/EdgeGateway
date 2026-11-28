using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Filters;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Ai;
using EdgeGateway.Host.Alarm;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Assets;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Connectivity;
using EdgeGateway.Host.Field;
using EdgeGateway.Host.HighAvailability;
using EdgeGateway.Host.Kpi;
using EdgeGateway.Host.Maintenance;
using EdgeGateway.Host.Notifications;
using EdgeGateway.Host.Reporting;
using EdgeGateway.Host.Scada;
using EdgeGateway.Host.Workers;
using EdgeGateway.Infrastructure.Retention;
using EdgeGateway.Infrastructure.Sqlite;
using EdgeGateway.Host.Tags;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace EdgeGateway.Host.Modules;

public static class EdgeGatewayModules
{
    public const string Platform = "platform";
    public const string Identity = "identity";
    public const string Assets = "assets";
    public const string Connectivity = "connectivity";
    public const string Tags = "tags";
    public const string Historian = "historian";
    public const string HighAvailability = "high-availability";
    public const string Alarms = "alarms";
    public const string Visualization = "visualization";
    public const string Maintenance = "maintenance";
    public const string Analytics = "analytics";
    public const string AiAdvisory = "ai-advisory";
    public const string System = "system";

    public static ModuleCatalog CreateCatalog() => new ModuleCatalog()
        .Register(new PlatformModule()).Register(new IdentityModule()).Register(new AssetModule())
        .Register(new HighAvailabilityModule()).Register(new ConnectivityModule()).Register(new TagModule())
        .Register(new HistorianModule()).Register(new AlarmModule()).Register(new VisualizationModule())
        .Register(new MaintenanceModule()).Register(new AnalyticsModule()).Register(new AiModule())
        .Register(new SystemModule());

    public static ModuleCatalog AddEdgeGatewayModules(this WebApplicationBuilder builder)
    {
        var catalog = CreateCatalog();
        catalog.RegisterServices(builder.Services, builder.Configuration, builder.Environment);
        return catalog;
    }
}

internal abstract class EdgeModuleBase(
    string id, string capability, ModulePlane plane, string[] dependencies, string[] paths) : IEdgeModule
{
    public string Id => id;
    public string Capability => capability;
    public ModulePlane Plane => plane;
    public IReadOnlyList<string> Dependencies => dependencies;
    public IReadOnlyList<string> OwnedPathPrefixes => paths;
    public virtual IReadOnlyList<Type> HostedServices => [];
    public virtual void RegisterServices(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment) { }
    public virtual void MapEndpoints(WebApplication app) { }
}

internal sealed class PlatformModule() : EdgeModuleBase(EdgeGatewayModules.Platform, "Shared persistence and runtime platform", ModulePlane.Foundation, [], ["Config", "Infrastructure"])
{
    public override IReadOnlyList<Type> HostedServices => [typeof(PurgeBackgroundService)];
    public override void RegisterServices(IServiceCollection s, IConfiguration c, IHostEnvironment e)
    {
        s.AddSingleton<ISqliteConnectionFactory, SqliteConnectionFactory>(); s.AddSingleton<ISqliteBatchWriter, SqliteBatchWriter>();
        s.AddSingleton<ISyncStatusRepository, SqliteSyncStatusRepository>(); s.AddSingleton<SqliteMigrator>();
        s.AddSingleton<IDiskMonitor, DiskMonitor>();
        s.AddSingleton<IDemoModeSettings>(p => p.GetRequiredService<RuntimeConfig>());
        s.AddSingleton<PurgeBackgroundService>(); s.AddSingleton<IRetentionEngine>(p => p.GetRequiredService<PurgeBackgroundService>());
        s.AddPostManagementWorker<PurgeBackgroundService>();
    }
}

internal sealed class IdentityModule() : EdgeModuleBase(EdgeGatewayModules.Identity, "Identity and authorization", ModulePlane.Control, [EdgeGatewayModules.Platform], ["Api/User", "Api/Rbac"])
{
    public override void RegisterServices(IServiceCollection s, IConfiguration c, IHostEnvironment e) => s.AddSingleton<IUserRepository, SqliteUserRepository>();
    public override void MapEndpoints(WebApplication app) { app.MapUserAdminApi(); app.MapUserDirectoryApi(); }
}

internal sealed class AssetModule() : EdgeModuleBase(EdgeGatewayModules.Assets, "Industrial asset model", ModulePlane.Data, [EdgeGatewayModules.Platform], ["Assets"])
{
    public override void RegisterServices(IServiceCollection s, IConfiguration c, IHostEnvironment e) => s.AddSingleton<IIndustrialAssetRepository, SqliteIndustrialAssetRepository>();
    public override void MapEndpoints(WebApplication app) => app.MapIndustrialAssetApi();
}

internal sealed class HighAvailabilityModule() : EdgeModuleBase(EdgeGatewayModules.HighAvailability, "Local active/passive leadership and fencing", ModulePlane.Control, [EdgeGatewayModules.Platform], ["HighAvailability"])
{
    public override IReadOnlyList<Type> HostedServices => [typeof(GatewayLeadershipService)];
    public override void RegisterServices(IServiceCollection s, IConfiguration c, IHostEnvironment e)
    {
        s.Configure<HaOptions>(o => { o.Enabled = Bool(c,"Ha:Enabled",o.Enabled); o.InstanceId=Val(c,"Ha:InstanceId",o.InstanceId); o.CoordinationPath=Val(c,"Ha:CoordinationPath",o.CoordinationPath); o.ReplicationPath=Val(c,"Ha:ReplicationPath",o.ReplicationPath); o.HeartbeatIntervalSeconds=Int(c,"Ha:HeartbeatIntervalSeconds",o.HeartbeatIntervalSeconds); o.LeaseDurationSeconds=Int(c,"Ha:LeaseDurationSeconds",o.LeaseDurationSeconds); o.ReplicationIntervalSeconds=Int(c,"Ha:ReplicationIntervalSeconds",o.ReplicationIntervalSeconds); o.ReplicateDatabase=Bool(c,"Ha:ReplicateDatabase",o.ReplicateDatabase); o.ReplicateConfiguration=Bool(c,"Ha:ReplicateConfiguration",o.ReplicateConfiguration); o.ApplyReplicaWhilePassive=Bool(c,"Ha:ApplyReplicaWhilePassive",o.ApplyReplicaWhilePassive); o.RequireReplicaForTakeover=Bool(c,"Ha:RequireReplicaForTakeover",o.RequireReplicaForTakeover); });
        s.AddSingleton<GatewayLeadershipService>(); s.AddSingleton<IGatewayLeadership>(p=>p.GetRequiredService<GatewayLeadershipService>()); s.AddSingleton<IHaReplicationBarrier>(p=>p.GetRequiredService<GatewayLeadershipService>()); s.AddSingleton<IReportExecutionGate,GatewayReportExecutionGate>(); s.AddPostManagementWorker<GatewayLeadershipService>();
    }
    public override void MapEndpoints(WebApplication app) => app.MapHaEndpoints();
    private static string Val(IConfiguration c,string k,string d)=>string.IsNullOrWhiteSpace(c[k])?d:c[k]!;
    private static int Int(IConfiguration c,string k,int d)=>int.TryParse(c[k],out var v)?v:d;
    private static bool Bool(IConfiguration c,string k,bool d)=>bool.TryParse(c[k],out var v)?v:d;
}

internal sealed class ConnectivityModule() : EdgeModuleBase(EdgeGatewayModules.Connectivity, "Southbound connections and isolated northbound data routes", ModulePlane.Data, [EdgeGatewayModules.Platform, EdgeGatewayModules.HighAvailability], ["Adapters", "Connectivity"])
{
    public override IReadOnlyList<Type> HostedServices => [typeof(AdapterHostedService),typeof(DataRouteWorker)];
    public override void RegisterServices(IServiceCollection s, IConfiguration c, IHostEnvironment e)
    {
        var accept = !bool.TryParse(c["OpcUa:AcceptUntrustedCertificates"],out var parsed) ? !e.IsProduction() : parsed;
        s.AddSingleton<ProtocolAdapterRegistry>(); s.AddSingleton<AdapterTagSynchronizer>(); s.AddSingleton<AdapterProvisioningService>();
        s.AddSingleton<IAdapterInstanceRepository,SqliteAdapterInstanceRepository>(); s.AddSingleton(p=>new AdapterInstanceFactory(p.GetRequiredService<ILoggerFactory>(),accept));
        s.AddSingleton<AdapterManager>(); s.AddSingleton<AdapterDiscoveryService>(); s.AddSingleton<IDiscoveryScanner,DiscoveryScanner>(); s.AddPostManagementWorker<AdapterHostedService>();
        s.AddSingleton<IDataRouteRepository,SqliteDataRouteRepository>();s.AddSingleton<DataRouteService>();s.AddPostManagementWorker<DataRouteWorker>();
    }
    public override void MapEndpoints(WebApplication app) { app.MapAdapterApi(); app.MapConnectivityApi(); }
}

internal sealed class TagModule() : EdgeModuleBase(EdgeGatewayModules.Tags, "Tag acquisition and supervisory writes", ModulePlane.Data, [EdgeGatewayModules.Platform, EdgeGatewayModules.Connectivity, EdgeGatewayModules.HighAvailability], ["Api/ApiEndpoints", "Workers/Ingestion", "Scada/TagWrite"])
{
    public override IReadOnlyList<Type> HostedServices => [typeof(IngestionWorker),typeof(CalculatedTagBootstrap)];
    public override void RegisterServices(IServiceCollection s,IConfiguration c,IHostEnvironment e)
    {
        s.AddSingleton<ITagRepository,SqliteTagRepository>(); s.AddSingleton<IMonitoringService,SqliteMonitoringService>();
        s.AddSingleton<ITagFilter>(new DeadbandFilter(c.GetValue<double?>("Filters:Deadband") ?? RuntimeConfigStore.Load().Deadband));
        s.AddSingleton<CalculatedTagEvaluator>(); s.AddPostManagementWorker<CalculatedTagBootstrap>(); s.AddSingleton<TagWriteService>(); s.AddSingleton<SboTokenStore>();
        s.AddSingleton<IngestionWorker>(); s.AddPostManagementWorker<IngestionWorker>(); s.AddSingleton<ExcelService>(); s.AddSingleton<CsvService>(); s.AddSingleton<TagEngineeringService>();
    }
    public override void MapEndpoints(WebApplication app) { app.MapEdgeGatewayApi(); app.MapTagEngineering(); }
}

internal sealed class HistorianModule() : EdgeModuleBase(EdgeGatewayModules.Historian, "Historian, retention and optional store-and-forward", ModulePlane.Data, [EdgeGatewayModules.Tags], ["Workers/DataSync", "Scada/History"])
{
    public override IReadOnlyList<Type> HostedServices => [typeof(DataSyncWorker)];
    public override void RegisterServices(IServiceCollection s,IConfiguration c,IHostEnvironment e)
    {
        s.AddSingleton<HistoryQueryService>(); s.AddOptions<SyncOptions>().Bind(c.GetSection(SyncOptions.SectionName)).Validate(o=>!o.Enabled||(Uri.TryCreate(o.Target,UriKind.Absolute,out var u)&&u.Scheme is "http" or "https"),"Sync:Enabled=true requires an absolute HTTP(S) Sync:Target.").Validate(o=>o.MaxAttempts is >=1 and <=10,"Sync:MaxAttempts must be between 1 and 10.").Validate(o=>o.IntervalSeconds>0,"Sync:IntervalSeconds must be positive.").ValidateOnStart(); s.AddSingleton<SyncHealthService>();
        if(c.GetValue<bool>("Sync:Enabled")){s.AddHttpClient("StoreAndForward");s.AddSingleton<ISyncTarget>(p=>{var o=p.GetRequiredService<Microsoft.Extensions.Options.IOptions<SyncOptions>>().Value;return new HttpStoreAndForwardTarget(p.GetRequiredService<IHttpClientFactory>().CreateClient("StoreAndForward"),new Uri(o.Target!,UriKind.Absolute),o.BearerToken,o.MaxAttempts);});s.AddSingleton<DataSyncWorker>();s.AddPostManagementWorker<DataSyncWorker>();} else Log.Information("Historian store-and-forward is disabled; no delivery worker is running.");
    }
}

internal sealed class AlarmModule() : EdgeModuleBase(EdgeGatewayModules.Alarms, "Alarm evaluation and notification", ModulePlane.Data, [EdgeGatewayModules.Historian], ["Alarm", "Notifications"])
{
    public override IReadOnlyList<Type> HostedServices => [typeof(AlarmEvaluatorBootstrap)];
    public override void RegisterServices(IServiceCollection s,IConfiguration c,IHostEnvironment e){s.AddSingleton<IScadaAlarmRepository,SqliteScadaAlarmRepository>();s.AddSingleton<ISmtpSettingsRepository,SqliteSmtpSettingsRepository>();s.AddSingleton<SmtpNotificationService>();s.AddSingleton<AlarmEvaluatorService>();s.AddPostManagementWorker<AlarmEvaluatorBootstrap>();s.AddSingleton<INotificationRepository,SqliteNotificationRepository>();}
    public override void MapEndpoints(WebApplication app)=>app.MapNotificationApi();
}

internal sealed class VisualizationModule() : EdgeModuleBase(EdgeGatewayModules.Visualization, "SCADA visualization and live telemetry", ModulePlane.Presentation, [EdgeGatewayModules.Historian,EdgeGatewayModules.Alarms,EdgeGatewayModules.Tags], ["Scada"])
{
    public override IReadOnlyList<Type> HostedServices => [typeof(TelemetryBroadcaster)];
    public override void RegisterServices(IServiceCollection s,IConfiguration c,IHostEnvironment e){s.AddSingleton<IScadaLayoutRepository,SqliteScadaLayoutRepository>();s.AddSingleton<IScadaEngineeringRepository,SqliteScadaEngineeringRepository>();s.AddSingleton<ScadaRuntimeService>();s.AddSingleton<KioskConfigRepository>();s.AddSingleton<TelemetryBroadcaster>();s.AddPostManagementWorker<TelemetryBroadcaster>();}
    public override void MapEndpoints(WebApplication app){app.MapScadaApi();app.MapScadaEngineeringApi();app.MapHub<EdgeHub>("/hubs/edge").RequireAuthorization(RbacPolicies.RequireViewer);}
}

internal sealed class MaintenanceModule() : EdgeModuleBase(EdgeGatewayModules.Maintenance, "Work orders", ModulePlane.Intelligence, [EdgeGatewayModules.Assets,EdgeGatewayModules.Alarms], ["Maintenance"])
{
    public override void RegisterServices(IServiceCollection s,IConfiguration c,IHostEnvironment e){s.AddSingleton<IWorkOrderRepository,SqliteWorkOrderRepository>();s.AddSingleton<IWorkOrderHistoryRepository,SqliteWorkOrderHistoryRepository>();s.AddSingleton<WorkOrderService>();}
    public override void MapEndpoints(WebApplication app)=>app.MapWorkOrderApi();
}

internal sealed class AnalyticsModule() : EdgeModuleBase(EdgeGatewayModules.Analytics, "OEE, energy and reports", ModulePlane.Intelligence, [EdgeGatewayModules.Historian,EdgeGatewayModules.Alarms], ["Kpi", "Reporting"])
{
    public override IReadOnlyList<Type> HostedServices => [typeof(ReportSchedulerService)];
    public override void RegisterServices(IServiceCollection s,IConfiguration c,IHostEnvironment e){s.Configure<OeeOptions>(o=>{o.SiteTimeZone=Value(c,"Oee:SiteTimeZone",o.SiteTimeZone);o.Shifts=Shifts(c);o.MachineStateTagIds=Array(c,"Oee:MachineStateTagIds",o.MachineStateTagIds);o.TotalPartsTagIds=Array(c,"Oee:TotalPartsTagIds",o.TotalPartsTagIds);o.GoodPartsTagIds=Array(c,"Oee:GoodPartsTagIds",o.GoodPartsTagIds);o.DefectivePartsTagIds=Array(c,"Oee:DefectivePartsTagIds",o.DefectivePartsTagIds);o.IdealCycleTimeTagIds=Array(c,"Oee:IdealCycleTimeTagIds",o.IdealCycleTimeTagIds);o.DefaultIdealCycleTimeSeconds=Double(c,"Oee:DefaultIdealCycleTimeSeconds",o.DefaultIdealCycleTimeSeconds);o.StateStaleAfterSeconds=Double(c,"Oee:StateStaleAfterSeconds",o.StateStaleAfterSeconds);o.CounterResetMinimumDrop=Double(c,"Oee:CounterResetMinimumDrop",o.CounterResetMinimumDrop);o.CounterResetDropRatio=Double(c,"Oee:CounterResetDropRatio",o.CounterResetDropRatio);o.CounterResetNearZero=Double(c,"Oee:CounterResetNearZero",o.CounterResetNearZero);});s.AddSingleton<OeeEngine>();s.AddSingleton<IOeeEngine>(p=>p.GetRequiredService<OeeEngine>());s.AddSingleton<IOeeSnapshotProvider>(p=>p.GetRequiredService<OeeEngine>());s.AddSingleton<IEnergyEngine,EnergyEngine>();s.AddReporting(c,e);}
    public override void MapEndpoints(WebApplication app){app.MapOeeEndpoints();app.MapReportingApi();}
    private static string Value(IConfiguration c,string k,string d)=>string.IsNullOrWhiteSpace(c[k])?d:c[k]!;
    private static double Double(IConfiguration c,string k,double d)=>double.TryParse(c[k],NumberStyles.Float,CultureInfo.InvariantCulture,out var v)?v:d;
    private static int Int(IConfiguration c,string k,int d)=>int.TryParse(c[k],NumberStyles.Integer,CultureInfo.InvariantCulture,out var v)?v:d;
    private static string[] Array(IConfiguration c,string k,string[] d){var a=c.GetSection(k).GetChildren().Select(x=>x.Value?.Trim()).Where(x=>!string.IsNullOrWhiteSpace(x)).Select(x=>x!).ToArray();if(a.Length>0)return a;return string.IsNullOrWhiteSpace(c[k])?d:c[k]!.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);}
    private static OeeShiftDefinition[] Shifts(IConfiguration c)=>c.GetSection("Oee:Shifts").GetChildren().Select((x,i)=>new OeeShiftDefinition{Name=Value(x,"Name",$"Shift {i+1}"),StartLocalTime=Value(x,"StartLocalTime","00:00"),DurationMinutes=Int(x,"DurationMinutes",480),DaysOfWeek=Array(x,"DaysOfWeek",[]),PlannedProductionIntervals=Intervals(x,"PlannedProductionIntervals"),PlannedBreaks=Intervals(x,"PlannedBreaks")}).ToArray();
    private static OeeScheduleInterval[] Intervals(IConfiguration c,string k)=>c.GetSection(k).GetChildren().Select((x,i)=>new OeeScheduleInterval{Name=Value(x,"Name",$"{k} {i+1}"),StartOffsetMinutes=Int(x,"StartOffsetMinutes",0),DurationMinutes=Int(x,"DurationMinutes",0)}).ToArray();
}

internal sealed class AiModule() : EdgeModuleBase(EdgeGatewayModules.AiAdvisory, "Configured AI advisory services", ModulePlane.Intelligence, [EdgeGatewayModules.Analytics,EdgeGatewayModules.Alarms], ["Ai"])
{
    public override IReadOnlyList<Type> HostedServices => [typeof(AiAnomalyBootstrap)];
    public override void RegisterServices(IServiceCollection s,IConfiguration c,IHostEnvironment e){var o=new DeepSeekOptions{ApiKey=c["DeepSeek:ApiKey"]??Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY")??string.Empty,BaseUrl=c["DeepSeek:BaseUrl"]??"https://api.deepseek.com",Model=c["DeepSeek:Model"]??"deepseek-chat",TimeoutSeconds=int.TryParse(c["DeepSeek:TimeoutSeconds"],out var t)?t:60};s.AddSingleton(o);s.AddHttpClient<DeepSeekClient>();s.AddSingleton<AiLayoutGeneratorService>();s.AddSingleton<AiAnomalyDetector>();s.AddSingleton<AiNaturalLanguageQueryService>();s.AddSingleton<AiAlarmRationalizationService>();s.AddPostManagementWorker<AiAnomalyBootstrap>();}
    public override void MapEndpoints(WebApplication app)=>app.MapAiApi();
}

internal sealed class SystemModule() : EdgeModuleBase(
    EdgeGatewayModules.System,
    "Diagnostics, recovery, deployment and field lifecycle APIs",
    ModulePlane.Presentation,
    [
        EdgeGatewayModules.Platform,
        EdgeGatewayModules.HighAvailability,
        EdgeGatewayModules.Assets,
        EdgeGatewayModules.Connectivity,
        EdgeGatewayModules.Tags,
        EdgeGatewayModules.Historian,
        EdgeGatewayModules.Alarms,
        EdgeGatewayModules.Visualization,
        EdgeGatewayModules.Maintenance
    ],
    ["Api/Diagnostics", "Api/Backup", "Api/Metrics", "Deployment", "Migration", "Field"])
{
    public override void RegisterServices(IServiceCollection s,IConfiguration c,IHostEnvironment e)
    {
        s.AddSingleton<SystemDiagnosticsSampler>();
        s.AddSingleton<HubConnectionCounter>();
        s.AddSingleton<DiagnosticsService>();
        s.AddFieldLifecycleRuntime(c, e);
    }

    public override void MapEndpoints(WebApplication app)
    {
        app.MapHealthChecks();
        app.MapDiagnosticsEndpoints();
        app.MapBackupEndpoints();
        app.MapMetricsEndpoints();
        app.MapFieldLifecycleRuntime();
    }
}
