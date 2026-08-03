using System.Globalization;
using System.Text;
using System.Text.Json;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Filters;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Alarm;
using EdgeGateway.Host.Kpi;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Workers;
using EdgeGateway.Infrastructure.Retention;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Serilog.Events;

// ---- Serilog yapılandırılmış loglama (AOT-güvenli, kod-tabanlı) ---------
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .Enrich.WithMachineName()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(
        path: "/data/logs/edgegateway-.log",
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30,
        fileSizeLimitBytes: 10 * 1024 * 1024,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

try
{
    Log.Information("EdgeGateway başlatılıyor...");

    var builder = WebApplication.CreateSlimBuilder(args);

    // Serilog'u ASP.NET Core günlük altyapısına bağla
    builder.Host.UseSerilog();

    // AOT uyumlu JSON serileştirme: reflection yerine source-generated bağlam.
    builder.Services.ConfigureHttpJsonOptions(options =>
    {
        options.SerializerOptions.TypeInfoResolverChain.Insert(0, EdgeJsonContext.Default);
    });

    // --- Kimlik doğrulama: JWT Bearer (HS256) ---
    var jwtSecret = builder.Configuration.GetValue<string>("Jwt:Secret") ?? "EdgeGateway-DefaultSecret-ChangeMe!";
    var jwtIssuer = builder.Configuration.GetValue<string>("Jwt:Issuer") ?? "EdgeGateway";
    var jwtAudience = builder.Configuration.GetValue<string>("Jwt:Audience") ?? "EdgeGatewayApi";

    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
                ValidateIssuer = true,
                ValidIssuer = jwtIssuer,
                ValidateAudience = true,
                ValidAudience = jwtAudience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            };
        });

    builder.Services.AddAuthorization();

    // --- CORS: Geliştirme sırasında React dev server için; üretimde güvenlik duvarı/ZTNA yönetir ---
    builder.Services.AddCors(options =>
    {
        options.AddDefaultPolicy(policy =>
        {
            policy.WithOrigins("http://localhost:5173", "http://localhost:3000")
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        });
    });

    // --- SignalR: Gerçek zamanlı veri akışı (WebSocket taşıma, SSE geri dönüş) ---
    builder.Services.AddSignalR();

    // --- Çalışma zamanı yapılandırması (UI üzerinden güncellenebilir, /data/config.json) ---
    var runtimeConfig = RuntimeConfigStore.Load();
    builder.Services.AddSingleton(runtimeConfig);

    // --- Yapılandırma bölümlerini seçeneklere bağla (AOT-güvenli: dinamik bağlayıcı yok) ---
    var sqliteConnection = builder.Configuration[$"{SqliteOptions.SectionName}:ConnectionString"];
    builder.Services.Configure<SqliteOptions>(options =>
    {
        if (!string.IsNullOrWhiteSpace(sqliteConnection))
        {
            options.ConnectionString = sqliteConnection;
        }
    });

    var purgeCheckInterval = builder.Configuration[$"{PurgeOptions.SectionName}:CheckInterval"];
    var purgeDiskPath = builder.Configuration[$"{PurgeOptions.SectionName}:DiskPath"];
    var purgeMaxAgeDays = builder.Configuration[$"{PurgeOptions.SectionName}:MaxAgeDays"];
    builder.Services.Configure<PurgeOptions>(options =>
    {
        if (TimeSpan.TryParse(purgeCheckInterval, CultureInfo.InvariantCulture, out var interval))
        {
            options.CheckInterval = interval;
        }

        if (!string.IsNullOrWhiteSpace(purgeDiskPath))
        {
            options.DiskPath = purgeDiskPath;
        }

        if (int.TryParse(purgeMaxAgeDays, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxAge))
        {
            options.MaxAgeDays = maxAge;
        }
    });

    // --- SQLite kalıcılık katmanı ---
    builder.Services.AddSingleton<ISqliteConnectionFactory, SqliteConnectionFactory>();
    builder.Services.AddSingleton<ISqliteBatchWriter, SqliteBatchWriter>();
    builder.Services.AddSingleton<ISyncStatusRepository, SqliteSyncStatusRepository>();
    builder.Services.AddSingleton<ITagRepository, SqliteTagRepository>();
    builder.Services.AddSingleton<IMonitoringService, SqliteMonitoringService>();
    builder.Services.AddSingleton<SqliteMigrator>();

    // --- Disk izleme (veri saklama motoru için) ---
    builder.Services.AddSingleton<IDiskMonitor, DiskMonitor>();

    // --- Deadband filtresi (yapılandırmadan gelir, varsayılan 0.5) ---
    const string deadbandKey = "Filters:Deadband";
    var deadband = runtimeConfig.Deadband;
    if (double.TryParse(builder.Configuration[deadbandKey], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDeadband))
    {
        deadband = parsedDeadband;
    }

    builder.Services.AddSingleton<ITagFilter>(new DeadbandFilter(deadband));

    // --- Purge motoru: aynı örnek hem arka plan servisi hem IRetentionEngine olarak ---
    builder.Services.AddSingleton<PurgeBackgroundService>();
    builder.Services.AddSingleton<IRetentionEngine>(sp => sp.GetRequiredService<PurgeBackgroundService>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<PurgeBackgroundService>());

    // --- Alarm motoru (SignalR broadcast destekli) ---
    builder.Services.AddSingleton<IAlarmEngine, AlarmEngine>();

    // --- KPI / Executive Dashboard motorları ---
    builder.Services.AddSingleton<IOeeEngine, OeeEngine>();
    builder.Services.AddSingleton<IEnergyEngine, EnergyEngine>();

    // --- Etiket keşif tarayıcısı ---
    builder.Services.AddSingleton<IDiscoveryScanner, DiscoveryScanner>();

    // --- Ana işlem hattı: singleton olarak kaydedilir; adaptörler Writer'a erişebilir ---
    builder.Services.AddSingleton<IngestionWorker>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<IngestionWorker>());

    // --- Veri senkronizasyon worker'ı (ACK-tabanlı watermark + purge tetikleme) ---
    // ISyncTarget: NoOp uygulaması (gerçek NAS/S3/Blob hedefi yapılandırılmadığında)
    builder.Services.AddSingleton<ISyncTarget, NoOpSyncTarget>();
    builder.Services.AddSingleton<DataSyncWorker>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<DataSyncWorker>());

    // --- Protokol Adaptör Kayıt Defteri (çoklu adaptör yönetimi) ---
    builder.Services.AddSingleton<ProtocolAdapterRegistry>();

    // --- MQTT test adaptörü (mosquitto'dan veri alır ve hatta iletir) ---
    builder.Services.AddSingleton<IProtocolAdapter>(sp =>
    {
        var logger = sp.GetRequiredService<ILogger<MqttTestAdapter>>();
        var config = new AdapterConfiguration
        {
            InstanceName = "mqtt-test",
            AdapterType = "MqttTest",
            AutoStart = true
        };
        return new MqttTestAdapter(config, logger);
    });
    builder.Services.AddHostedService<AdapterHostedService>();

    var app = builder.Build();

    // --- Ara katman (middleware) sıralaması ---
    app.UseCors();
    app.UseDefaultFiles();
    app.UseStaticFiles();

    // --- Kimlik doğrulama & yetkilendirme ---
    app.UseAuthentication();
    app.UseAuthorization();

    // --- Güvenlik ara katmanları ---
    app.UseRateLimiting();       // IP tabanlı rate limiting (429)
    app.UseJwtAuth();            // JWT Bearer token doğrulama (özel middleware)

    // --- Yönetim/izleme API uç noktaları ---
    app.MapEdgeGatewayApi();
    app.MapBackupEndpoints();

    // --- Prometheus metrik endpoint'i ---
    app.MapMetricsEndpoints();

    // --- SignalR hub endpoint ---
    app.MapHub<EdgeHub>("/hubs/edge");

    // --- React SPA geri dönüş (history API) ---
    app.MapFallbackToFile("index.html");

    // --- Başlangıçta şemayı (migration) uygula ---
    using (var scope = app.Services.CreateScope())
    {
        var migrator = scope.ServiceProvider.GetRequiredService<SqliteMigrator>();
        await migrator.MigrateAsync();
    }

    Log.Information("EdgeGateway başarıyla başlatıldı.");
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "EdgeGateway beklenmeyen bir hata nedeniyle başlatılamadı.");
}
finally
{
    Log.CloseAndFlush();
}