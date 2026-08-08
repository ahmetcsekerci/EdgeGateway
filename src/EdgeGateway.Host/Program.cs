using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Filters;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Alarm;
using EdgeGateway.Host.Kpi;
using EdgeGateway.Host.Ai;
using EdgeGateway.Host.Scada;
using EdgeGateway.Host.Maintenance;
using EdgeGateway.Host.Notifications;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Workers;
using EdgeGateway.Infrastructure.Retention;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Serilog.Events;

// ---- Kalıcı veri dizinlerini hazırla (log/sertifika/yedek) --------------
EdgeGateway.Host.GatewayPaths.EnsureCreated();

// ---- Serilog yapılandırılmış loglama (AOT-güvenli, kod-tabanlı) ---------
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .Enrich.WithMachineName()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(
        path: Path.Combine(EdgeGateway.Host.GatewayPaths.LogsDirectory, "edgegateway-.log"),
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
    // NOT: Boş dizge (docker-compose'daki "Jwt__Secret=${JWT_SECRET:-}" gibi
    // tanımsız bir değişkenden gelen "") null DEĞİLDİR; '??' ile yakalanmaz ve
    // sıfır uzunluklu imzalama anahtarı her isteği çökertir. Bu yüzden her yerde
    // IsNullOrWhiteSpace kullanılır.
    const string defaultJwtSecret = "EdgeGateway-DefaultSecret-ChangeMe!";

    static string ConfigOrDefault(IConfiguration cfg, string key, string fallback)
    {
        var value = cfg[key];
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    var jwtSecret = ConfigOrDefault(builder.Configuration, "Jwt:Secret", defaultJwtSecret);
    var jwtIssuer = ConfigOrDefault(builder.Configuration, "Jwt:Issuer", "EdgeGateway");
    var jwtAudience = ConfigOrDefault(builder.Configuration, "Jwt:Audience", "EdgeGatewayApi");

    // ÜRETİMDE varsayılan imzalama anahtarı kabul edilemez: bu anahtar herkese
    // açık kaynak kodda olduğundan, herhangi biri geçerli admin token'ı üretebilir.
    if (string.Equals(jwtSecret, defaultJwtSecret, StringComparison.Ordinal))
    {
        if (builder.Environment.IsProduction())
        {
            throw new InvalidOperationException(
                "Jwt:Secret yapılandırılmamış. Üretimde varsayılan imzalama anahtarı kullanılamaz — " +
                "Jwt__Secret ortam değişkenini en az 32 karakterlik rastgele bir değerle ayarlayın.");
        }

        Log.Warning(
            "GÜVENLİK: Varsayılan JWT imzalama anahtarı kullanılıyor. " +
            "Üretime almadan önce Jwt__Secret ortam değişkenini ayarlayın.");
    }

    var jwtPassword = builder.Configuration.GetValue<string>("Jwt:Password");
    if (string.IsNullOrWhiteSpace(jwtPassword) && builder.Environment.IsProduction())
    {
        throw new InvalidOperationException(
            "Jwt:Password yapılandırılmamış. Üretimde varsayılan yönetici parolası kullanılamaz — " +
            "Jwt__Username ve Jwt__Password ortam değişkenlerini ayarlayın.");
    }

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

    // --- RBAC: Role-based authorization policies (admin | supervisor | operator | viewer) ---
    builder.Services.AddRbacAuthorization();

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
    // Hub yükleri de source-generated bağlamı kullanır; aksi halde Native AOT
    // yayınında reflection tabanlı serileştirme çalışma zamanında başarısız olur.
    builder.Services.AddSignalR()
        .AddJsonProtocol(options =>
        {
            options.PayloadSerializerOptions.TypeInfoResolverChain.Insert(0, EdgeJsonContext.Default);
        });

    // --- Çalışma zamanı yapılandırması (UI üzerinden güncellenebilir, /data/config.json) ---
    var runtimeConfig = RuntimeConfigStore.Load();

    // Ortam değişkenleri (docker-compose: MQTT__Host, MQTT__Port, MQTT__Topic)
    // kayıtlı config.json değerlerinin ÜZERİNE yazar. Aksi halde konteyner
    // ortam ayarları sessizce yok sayılırdı.
    var mqttHost = builder.Configuration["MQTT:Host"];
    if (!string.IsNullOrWhiteSpace(mqttHost))
    {
        runtimeConfig.MqttHost = mqttHost;
    }

    if (int.TryParse(builder.Configuration["MQTT:Port"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mqttPort)
        && mqttPort is > 0 and <= 65535)
    {
        runtimeConfig.MqttPort = mqttPort;
    }

    var mqttTopic = builder.Configuration["MQTT:Topic"];
    if (!string.IsNullOrWhiteSpace(mqttTopic))
    {
        runtimeConfig.MqttTopic = mqttTopic;
    }

    // Modbus ortam değişkeni geçersiz kılmaları (docker-compose: Modbus__Host/Port).
    var modbusHost = builder.Configuration["Modbus:Host"];
    if (!string.IsNullOrWhiteSpace(modbusHost))
    {
        runtimeConfig.ModbusHost = modbusHost;
    }

    if (int.TryParse(builder.Configuration["Modbus:Port"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var modbusPort)
        && modbusPort is > 0 and <= 65535)
    {
        runtimeConfig.ModbusPort = modbusPort;
    }

    if (int.TryParse(builder.Configuration["Modbus:UnitId"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var modbusUnit)
        && modbusUnit is >= 0 and <= 255)
    {
        runtimeConfig.ModbusUnitId = modbusUnit;
    }

    if (bool.TryParse(builder.Configuration["Modbus:Enabled"], out var modbusEnabled))
    {
        runtimeConfig.ModbusEnabled = modbusEnabled;
    }

    // OPC UA uç noktası ortam/appsettings geçersiz kılması (OpcUa__DefaultEndpoint).
    var opcUaEndpointOverride = builder.Configuration["OpcUa:DefaultEndpoint"];
    if (!string.IsNullOrWhiteSpace(opcUaEndpointOverride))
    {
        runtimeConfig.OpcUaEndpoint = opcUaEndpointOverride;
    }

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
    var purgeAuditMaxAgeDays = builder.Configuration[$"{PurgeOptions.SectionName}:AuditMaxAgeDays"];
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

        if (int.TryParse(purgeAuditMaxAgeDays, NumberStyles.Integer, CultureInfo.InvariantCulture, out var auditMaxAge)
            && auditMaxAge > 0)
        {
            options.AuditMaxAgeDays = auditMaxAge;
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

    // --- Kullanıcı hesapları (RBAC) ---
    builder.Services.AddSingleton<IUserRepository, SqliteUserRepository>();

    // --- Bakım iş emirleri (work orders) + zaman çizelgesi + bildirimler ---
    builder.Services.AddSingleton<IWorkOrderRepository, SqliteWorkOrderRepository>();
    builder.Services.AddSingleton<IWorkOrderHistoryRepository, SqliteWorkOrderHistoryRepository>();
    builder.Services.AddSingleton<INotificationRepository, SqliteNotificationRepository>();
    builder.Services.AddSingleton<EdgeGateway.Host.Maintenance.WorkOrderService>();

    // --- SCADA/HMI katmanı: düzenler, alarm kuralları/olayları, SMTP, geçmiş ---
    builder.Services.AddSingleton<IScadaLayoutRepository, SqliteScadaLayoutRepository>();
    builder.Services.AddSingleton<IScadaAlarmRepository, SqliteScadaAlarmRepository>();
    builder.Services.AddSingleton<ISmtpSettingsRepository, SqliteSmtpSettingsRepository>();
    builder.Services.AddSingleton<SmtpNotificationService>();
    builder.Services.AddSingleton<AlarmEvaluatorService>();
    builder.Services.AddSingleton<HistoryQueryService>();
    builder.Services.AddHostedService<AlarmEvaluatorBootstrap>();
    builder.Services.AddHostedService<AlarmEscalationService>();

    // --- Hesaplanan (türetilmiş) etiket motoru ---
    builder.Services.AddSingleton<CalculatedTagEvaluator>();
    builder.Services.AddHostedService<CalculatedTagBootstrap>();

    // --- Etiket yazma (supervisory control) + denetim izi ---
    builder.Services.AddSingleton<TagWriteService>();

    // --- Kiosk / çalışma zamanı gösterim profilleri ---
    builder.Services.AddSingleton<KioskConfigRepository>();

    // --- AI düzen üretimi (DeepSeek + kural tabanlı geri düşüş) ---
    // Anahtar öncelik sırası: DeepSeek:ApiKey → DEEPSEEK_API_KEY ortam değişkeni.
    var deepSeekOptions = new DeepSeekOptions
    {
        ApiKey = ConfigOrDefault(builder.Configuration, "DeepSeek:ApiKey",
                     Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY") ?? string.Empty),
        BaseUrl = ConfigOrDefault(builder.Configuration, "DeepSeek:BaseUrl", "https://api.deepseek.com"),
        Model = ConfigOrDefault(builder.Configuration, "DeepSeek:Model", "deepseek-chat"),
        TimeoutSeconds = int.TryParse(builder.Configuration["DeepSeek:TimeoutSeconds"], out var aiTimeout)
            ? aiTimeout : 60,
    };
    builder.Services.AddSingleton(deepSeekOptions);

    if (deepSeekOptions.IsConfigured)
    {
        Log.Information("AI düzen üretimi: DeepSeek etkin (model {Model}).", deepSeekOptions.Model);
    }
    else
    {
        Log.Information(
            "AI düzen üretimi: API anahtarı yok — kural tabanlı motor kullanılacak " +
            "(DEEPSEEK_API_KEY ile etkinleştirin).");
    }

    builder.Services.AddHttpClient<DeepSeekClient>();
    builder.Services.AddSingleton<AiLayoutGeneratorService>();

    // --- Phase 5: Gelişmiş AI servisleri ---
    builder.Services.AddSingleton<AiAnomalyDetector>();
    builder.Services.AddSingleton<AiNaturalLanguageQueryService>();
    builder.Services.AddSingleton<AiAlarmRationalizationService>();
    builder.Services.AddHostedService<AiAnomalyBootstrap>();

    // --- KPI / Executive Dashboard motorları ---
    builder.Services.AddSingleton<IOeeEngine, OeeEngine>();
    builder.Services.AddSingleton<IEnergyEngine, EnergyEngine>();

    // --- Excel ve CSV içe/dışa aktarım servisleri ---
    builder.Services.AddSingleton<ExcelService>();
    builder.Services.AddSingleton<CsvService>();

    // --- Etiket keşif tarayıcısı ---
    builder.Services.AddSingleton<IDiscoveryScanner, DiscoveryScanner>();

    // --- Canlı telemetri yayıncısı (SignalR, 250ms'de bir toplu mesaj) ---
    builder.Services.AddSingleton<TelemetryBroadcaster>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<TelemetryBroadcaster>());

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

    // --- Etiket → adaptör dağıtıcısı (keşif sonrası canlı abonelik yenileme) ---
    builder.Services.AddSingleton<AdapterTagSynchronizer>();

    // --- Adaptör sağlama & tanılama (bağlantı testi, Kaydet & Uygula, zorla yeniden bağlan) ---
    builder.Services.AddSingleton<AdapterProvisioningService>();

    // --- OPC UA adaptörü: endüstriyel PLC/sunucu aboneliği ---
    // Uç nokta öncelik sırası: OpcUa:DefaultEndpoint yapılandırması → opc-plc varsayılanı.
    // Uç nokta artık RuntimeConfig üzerinden yönetilir (UI'dan düzenlenebilir, config.json'a kalıcı).
    var opcUaEndpoint = runtimeConfig.OpcUaEndpoint;
    var opcUaPublishingInterval =
        int.TryParse(builder.Configuration["OpcUa:PublishingIntervalMs"], out var opcInterval) ? opcInterval : 500;
    // Güvenlik: açık "OpcUa:UseSecurity" bayrağı VEYA RuntimeConfig'deki politika None dışıysa etkin.
    var opcUaUseSecurity =
        (bool.TryParse(builder.Configuration["OpcUa:UseSecurity"], out var opcSec) && opcSec)
        || !string.Equals(runtimeConfig.OpcUaSecurityPolicy, "None", StringComparison.OrdinalIgnoreCase);

    // Üretimde OPC UA sunucu sertifikasını doğrula (MITM koruması).
    // Yapılandırma ANAHTARI TANIMSIZSA: Production'da varsayılan false (güvenli),
    // Development/simülatörde true (kendinden imzalı sertifikalarla çalışma kolaylığı).
    var opcUaAcceptUntrusted =
        !bool.TryParse(builder.Configuration["OpcUa:AcceptUntrustedCertificates"], out var opcAccept)
            ? !builder.Environment.IsProduction()
            : opcAccept;

    // Üretimde güvenilmeyen sertifikaların açıkça açılması ciddi bir MITM riskidir;
    // gizli kalmasın diye kritik seviyede uyarı bas.
    if (opcUaAcceptUntrusted && builder.Environment.IsProduction())
    {
        Log.Warning(
            "GÜVENLİK: OpcUa:AcceptUntrustedCertificates=true Production ortamında açık — " +
            "güvenilmeyen (kendinden imzalı) OPC UA sunucu sertifikaları kabul edilecek (MITM riski). " +
            "Sunucu sertifikasını /data/certificates/opcua/trusted altına ekleyip bu değeri false yapın.");
    }
    else if (!opcUaAcceptUntrusted)
    {
        Log.Information(
            "OpcUa sertifika doğrulaması ETKİN — güvenilmeyen sunucu sertifikaları reddedilecek " +
            "(/data/certificates/opcua/rejected altına yazılır).");
    }

    builder.Services.AddSingleton<IProtocolAdapter>(sp =>
    {
        var logger = sp.GetRequiredService<ILogger<OpcUaAdapter>>();
        var config = new AdapterConfiguration
        {
            InstanceName = AdapterTypeKey.Instances.OpcUa,
            AdapterType = "OpcUa",
            AutoStart = true,
            Parameters = new JsonObject
            {
                ["EndpointUrl"] = opcUaEndpoint,
                ["PublishingIntervalMs"] = opcUaPublishingInterval,
                ["SessionTimeoutMs"] = 30000,
                ["UseSecurity"] = opcUaUseSecurity,
                ["AcceptUntrustedCertificates"] = opcUaAcceptUntrusted,
                ["ReconnectInitialDelayMs"] = 1000,
                ["ReconnectMaxDelayMs"] = 30000
            }
        };
        return new OpcUaAdapter(config, logger);
    });

    // --- MQTT adaptörü (mosquitto'dan veri alır ve hatta iletir) ---
    builder.Services.AddSingleton<IProtocolAdapter>(sp =>
    {
        var logger = sp.GetRequiredService<ILogger<MqttTestAdapter>>();
        var config = new AdapterConfiguration
        {
            InstanceName = AdapterTypeKey.Instances.Mqtt,
            AdapterType = "MqttTest",
            AutoStart = true,
            Parameters = new JsonObject
            {
                ["Host"] = runtimeConfig.MqttHost,
                ["Port"] = runtimeConfig.MqttPort,
                ["Topic"] = runtimeConfig.MqttTopic,
                ["ClientId"] = runtimeConfig.MqttClientId,
                ["Username"] = runtimeConfig.MqttUsername,
                ["Password"] = runtimeConfig.MqttPassword
            }
        };
        return new MqttTestAdapter(config, logger);
    });

    // --- Modbus TCP adaptörü (canlı yayın: modbus-sim'den holding register okur) ---
    // İçe aktarılan Modbus etiketleri (Protocol=modbus, AdapterInstance=modbus-primary)
    // AdapterTagSynchronizer tarafından bu örneğe atanır ve periyodik olarak
    // yoklanır → DeadbandFilter → SignalR → SensorData.
    builder.Services.AddSingleton<IProtocolAdapter>(sp =>
    {
        var logger = sp.GetRequiredService<ILogger<ModbusTcpAdapter>>();
        var config = new AdapterConfiguration
        {
            InstanceName = AdapterTypeKey.Instances.Modbus,
            AdapterType = "ModbusTcp",
            AutoStart = runtimeConfig.ModbusEnabled,
            Parameters = new JsonObject
            {
                ["Host"] = runtimeConfig.ModbusHost,
                ["Port"] = runtimeConfig.ModbusPort,
                ["UnitIdentifier"] = runtimeConfig.ModbusUnitId,
                ["PollIntervalMs"] = runtimeConfig.ModbusPollIntervalMs
            }
        };
        return new ModbusTcpAdapter(config, logger);
    });

    // --- Sparkplug B adaptörü (Eclipse Tahu uyumlu, varsayılan kapalı) ---
    builder.Services.AddSingleton<IProtocolAdapter>(sp =>
    {
        var logger = sp.GetRequiredService<ILogger<SparkplugBAdapter>>();
        var config = new AdapterConfiguration
        {
            InstanceName = AdapterTypeKey.Instances.SparkplugB,
            AdapterType = "SparkplugB",
            AutoStart = false,
            Parameters = new JsonObject
            {
                ["BrokerHost"] = "localhost",
                ["BrokerPort"] = 1883,
                ["GroupId"] = "EdgeGateway",
                ["EdgeNodeId"] = "gateway-01",
                ["KeepAliveSeconds"] = 30,
                ["PublishIntervalMs"] = 1000
            }
        };
        return new SparkplugBAdapter(config, logger);
    });

    // Adaptörleri kayıt defterine ekler, etiketleri dağıtır ve başlatır.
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
    app.UseSecurityHeaders();    // HSTS, CSP, X-Frame-Options, X-Content-Type-Options
    app.UseRateLimiting();       // IP tabanlı rate limiting (429)
    app.UseJwtAuth();            // JWT Bearer token doğrulama + RBAC (özel middleware)

    // --- Sağlık denetimi uç noktaları (K8s / Docker healthcheck) ---
    app.MapHealthChecks();

    // --- Yönetim/izleme API uç noktaları ---
    app.MapEdgeGatewayApi();
    app.MapScadaApi();
    app.MapAiApi();
    app.MapBackupEndpoints();
    app.MapUserAdminApi();
    app.MapWorkOrderApi();
    app.MapNotificationApi();
    app.MapAdapterApi();

    // --- Prometheus metrik endpoint'i ---
    app.MapMetricsEndpoints();

    // --- SignalR hub endpoint ---
    app.MapHub<EdgeHub>("/hubs/edge");

    // --- React SPA geri dönüş (history API) ---
    // ÖNEMLİ: Yalnızca UI rotaları index.html'e düşmelidir. Koşulsuz bir
    // MapFallbackToFile, eşleşmeyen /api/... GET isteklerine de 200 + HTML
    // döndürür; bu, gerçek 404'leri gizler ve istemci tarafında "JSON yerine
    // HTML geldi" hatalarına yol açar. API ve hub yolları hariç tutulur.
    app.MapFallback(async context =>
    {
        var path = context.Request.Path;

        if (path.StartsWithSegments("/api") ||
            path.StartsWithSegments("/hubs") ||
            path.StartsWithSegments("/metrics") ||
            path.StartsWithSegments("/health") ||
            path.StartsWithSegments("/ready"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                $"{{\"error\":\"Endpoint bulunamadı: {path}\"}}");
            return;
        }

        // SPA rotası: index.html döndür (React Router istemcide çözer).
        var indexPath = Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "index.html");
        if (!File.Exists(indexPath))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(indexPath);
    });

    // --- Başlangıçta şemayı (migration) uygula ---
    using (var scope = app.Services.CreateScope())
    {
        var migrator = scope.ServiceProvider.GetRequiredService<SqliteMigrator>();
        await migrator.MigrateAsync();

        // --- Varsayılan yönetici hesabını tohumla (users tablosu boşsa) ---
        // Kimlik bilgileri Jwt:Username / Jwt:Password'dan alınır (yoksa
        // admin / edgegateway — mevcut legacy varsayılanıyla aynı). İlk girişte
        // parolayı /settings/users üzerinden değiştirin.
        var userRepo = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        if (await userRepo.CountAsync() == 0)
        {
            static string Or(string? v, string f) => string.IsNullOrWhiteSpace(v) ? f : v;
            var seedUser = Or(builder.Configuration["Jwt:Username"], "admin");
            var seedPass = Or(builder.Configuration["Jwt:Password"], "edgegateway");

            await userRepo.CreateAsync(new EdgeGateway.Core.Models.UserAccount
            {
                Username = seedUser,
                PasswordHash = EdgeGateway.Core.Security.PasswordHasher.Hash(seedPass),
                FullName = "Administrator",
                Role = "admin",
                Enabled = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });

            Log.Warning(
                "Varsayılan yönetici hesabı '{User}' oluşturuldu. GÜVENLİK: İlk girişten " +
                "sonra parolayı Ayarlar → Kullanıcılar üzerinden değiştirin.", seedUser);
        }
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