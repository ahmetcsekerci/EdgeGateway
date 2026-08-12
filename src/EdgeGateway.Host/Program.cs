using System.Globalization;
using System.Security.Cryptography;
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
using EdgeGateway.Host.Assets;
using EdgeGateway.Host.Notifications;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.HighAvailability;
using EdgeGateway.Host.Reporting;
using EdgeGateway.Host.Workers;
using EdgeGateway.Infrastructure.Retention;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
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

    static string[] ConfigArrayOrDefault(IConfiguration cfg, string key, string[] fallback)
    {
        var children = cfg.GetSection(key).GetChildren()
            .Select(child => child.Value?.Trim())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToArray();
        if (children.Length > 0)
        {
            return children;
        }

        var scalar = cfg[key];
        if (!string.IsNullOrWhiteSpace(scalar))
        {
            var values = scalar.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (values.Length > 0)
            {
                return values;
            }
        }

        return fallback;
    }

    static int ConfigIntOrDefault(IConfiguration cfg, string key, int fallback)
    {
        var raw = cfg[key];
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        throw new InvalidOperationException($"Configuration value '{key}' must be an integer.");
    }

    static OeeScheduleInterval[] ConfigOeeIntervals(IConfiguration section, string key)
    {
        return section.GetSection(key).GetChildren()
            .Select((item, index) => new OeeScheduleInterval
            {
                Name = ConfigOrDefault(item, "Name", $"{key} {index + 1}"),
                StartOffsetMinutes = ConfigIntOrDefault(item, "StartOffsetMinutes", 0),
                DurationMinutes = ConfigIntOrDefault(item, "DurationMinutes", 0),
            })
            .ToArray();
    }

    static OeeShiftDefinition[] ConfigOeeShifts(IConfiguration configuration)
    {
        return configuration.GetSection("Oee:Shifts").GetChildren()
            .Select((shift, index) => new OeeShiftDefinition
            {
                Name = ConfigOrDefault(shift, "Name", $"Shift {index + 1}"),
                StartLocalTime = ConfigOrDefault(shift, "StartLocalTime", "00:00"),
                DurationMinutes = ConfigIntOrDefault(shift, "DurationMinutes", 480),
                DaysOfWeek = ConfigArrayOrDefault(shift, "DaysOfWeek", []),
                PlannedProductionIntervals = ConfigOeeIntervals(shift, "PlannedProductionIntervals"),
                PlannedBreaks = ConfigOeeIntervals(shift, "PlannedBreaks"),
            })
            .ToArray();
    }

    static string GetOrCreateDevelopmentJwtSecret(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("Development JWT secret path has no parent directory."));

        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using var stream = new FileStream(
                    path,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None);

                if (stream.Length > 0)
                {
                    var existingBytes = new byte[checked((int)stream.Length)];
                    stream.ReadExactly(existingBytes);
                    var existing = Encoding.UTF8.GetString(existingBytes).Trim();
                    if (existing.Length >= 32)
                    {
                        return existing;
                    }
                }

                var generated = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
                var bytes = Encoding.UTF8.GetBytes(generated);
                stream.SetLength(0);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);

                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                return generated;
            }
            catch (IOException) when (attempt < 19)
            {
                Thread.Sleep(100);
            }
        }

        throw new IOException($"Development JWT secret could not be created or read at '{path}'.");
    }

    // Persist ASP.NET Core protection keys so container recreation does not
    // invalidate protected state. HA Compose points both members at /ha.
    var dataProtectionKeysPath = ConfigOrDefault(
        builder.Configuration,
        "DataProtection:KeysPath",
        Path.Combine(EdgeGateway.Host.GatewayPaths.DataRoot, "dataprotection"));
    Directory.CreateDirectory(dataProtectionKeysPath);
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath))
        .SetApplicationName("EdgeGateway");

    var configuredJwtSecret = builder.Configuration["Jwt:Secret"];
    var insecureOrMissingJwtSecret = string.IsNullOrWhiteSpace(configuredJwtSecret)
        || string.Equals(configuredJwtSecret, defaultJwtSecret, StringComparison.Ordinal);

    if (builder.Environment.IsProduction() && insecureOrMissingJwtSecret)
    {
        throw new InvalidOperationException(
            "Jwt:Secret yapılandırılmamış. Üretimde varsayılan imzalama anahtarı kullanılamaz — " +
            "Jwt__Secret ortam değişkenini en az 32 karakterlik rastgele bir değerle ayarlayın.");
    }

    var jwtSecret = insecureOrMissingJwtSecret
        ? GetOrCreateDevelopmentJwtSecret(Path.Combine(dataProtectionKeysPath, "development-jwt-secret.key"))
        : configuredJwtSecret!;

    if (jwtSecret.Length < 32)
    {
        throw new InvalidOperationException("Jwt:Secret en az 32 karakter olmalıdır.");
    }

    // All JWT producers/validators resolve the exact same generated value. The
    // development key is persisted on the shared HA volume, so tokens and encrypted
    // SMTP settings remain valid after a failover/restart.
    builder.Configuration["Jwt:Secret"] = jwtSecret;
    if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EDGE_SECRET_KEY")))
    {
        Environment.SetEnvironmentVariable("EDGE_SECRET_KEY", jwtSecret);
    }

    var jwtIssuer = ConfigOrDefault(builder.Configuration, "Jwt:Issuer", "EdgeGateway");
    var jwtAudience = ConfigOrDefault(builder.Configuration, "Jwt:Audience", "EdgeGatewayApi");

    if (insecureOrMissingJwtSecret)
    {
        Log.Warning(
            "Development JWT imzalama anahtarı {Path} altında oluşturuldu/yüklendi. " +
            "Production için Jwt__Secret secret-manager üzerinden açıkça sağlanmalıdır.",
            Path.Combine(dataProtectionKeysPath, "development-jwt-secret.key"));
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
            // Preserve compact JWT claim names (notably "role") so the
            // hierarchical RBAC handler sees the same claims as JwtAuthMiddleware.
            options.MapInboundClaims = false;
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
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    // Browsers cannot set an Authorization header on the WebSocket
                    // upgrade. SignalR therefore sends the bearer token as
                    // `access_token`; accept it only for the hub path.
                    var accessToken = context.Request.Query["access_token"];
                    if (accessToken.Count > 0
                        && !string.IsNullOrWhiteSpace(accessToken[0])
                        && context.HttpContext.Request.Path.StartsWithSegments("/hubs/edge"))
                    {
                        context.Token = accessToken[0];
                    }

                    return Task.CompletedTask;
                }
            };
        });

    builder.Services.AddAuthorization();
    builder.Services.AddSingleton(TimeProvider.System);

    // --- RBAC: Role-based authorization policies (admin | supervisor | operator | viewer) ---
    builder.Services.AddRbacAuthorization();

    // Honor the client IP forwarded by the leader-aware HAProxy before any
    // IP-based control runs. TrustedProxyForwarding clears ASP.NET's broad
    // defaults and accepts one hop only from explicitly configured proxy IPs.
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
        TrustedProxyForwarding.Configure(options, builder.Configuration));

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

    // --- Süreç sağlığı (System Diagnostics) ---
    // Singleton: CPU örnekleyici ardışık çağrılar arasında son örneği saklar;
    // bağlantı sayacı EdgeHub tarafından güncellenir. İkisi de /monitoring/status'ı besler.
    builder.Services.AddSingleton<SystemDiagnosticsSampler>();
    builder.Services.AddSingleton<HubConnectionCounter>();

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
    builder.Services.AddSingleton<IIndustrialAssetRepository, SqliteIndustrialAssetRepository>();

    // --- Active/passive HA: shared lease, heartbeat and online SQLite/config replica ---
    builder.Services.Configure<HaOptions>(options =>
    {
        if (bool.TryParse(builder.Configuration["Ha:Enabled"], out var enabled))
        {
            options.Enabled = enabled;
        }

        options.InstanceId = ConfigOrDefault(builder.Configuration, "Ha:InstanceId", options.InstanceId);
        options.CoordinationPath = ConfigOrDefault(
            builder.Configuration, "Ha:CoordinationPath", options.CoordinationPath);
        options.ReplicationPath = ConfigOrDefault(
            builder.Configuration, "Ha:ReplicationPath", options.ReplicationPath);

        if (int.TryParse(builder.Configuration["Ha:HeartbeatIntervalSeconds"], out var heartbeat))
        {
            options.HeartbeatIntervalSeconds = heartbeat;
        }
        if (int.TryParse(builder.Configuration["Ha:LeaseDurationSeconds"], out var lease))
        {
            options.LeaseDurationSeconds = lease;
        }
        if (int.TryParse(builder.Configuration["Ha:ReplicationIntervalSeconds"], out var replication))
        {
            options.ReplicationIntervalSeconds = replication;
        }
        if (bool.TryParse(builder.Configuration["Ha:ReplicateDatabase"], out var replicateDatabase))
        {
            options.ReplicateDatabase = replicateDatabase;
        }
        if (bool.TryParse(builder.Configuration["Ha:ReplicateConfiguration"], out var replicateConfiguration))
        {
            options.ReplicateConfiguration = replicateConfiguration;
        }
        if (bool.TryParse(builder.Configuration["Ha:ApplyReplicaWhilePassive"], out var applyReplica))
        {
            options.ApplyReplicaWhilePassive = applyReplica;
        }
        if (bool.TryParse(builder.Configuration["Ha:RequireReplicaForTakeover"], out var requireReplica))
        {
            options.RequireReplicaForTakeover = requireReplica;
        }
    });
    builder.Services.AddSingleton<GatewayLeadershipService>();
    builder.Services.AddSingleton<IGatewayLeadership>(sp =>
        sp.GetRequiredService<GatewayLeadershipService>());
    builder.Services.AddSingleton<IHaReplicationBarrier>(sp =>
        sp.GetRequiredService<GatewayLeadershipService>());
    builder.Services.AddSingleton<IReportExecutionGate, GatewayReportExecutionGate>();
    // Register leadership before all side-effecting workers so election begins first.
    builder.Services.AddHostedService(sp => sp.GetRequiredService<GatewayLeadershipService>());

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
    builder.Services.AddReporting(builder.Configuration, builder.Environment);
    builder.Services.AddHostedService<AlarmEvaluatorBootstrap>();
    builder.Services.AddHostedService<AlarmEscalationService>();

    // --- Hesaplanan (türetilmiş) etiket motoru ---
    builder.Services.AddSingleton<CalculatedTagEvaluator>();
    builder.Services.AddHostedService<CalculatedTagBootstrap>();

    // --- Etiket yazma (supervisory control) + denetim izi ---
    builder.Services.AddSingleton<TagWriteService>();
    builder.Services.AddSingleton<SboTokenStore>();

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
    builder.Services.Configure<OeeOptions>(options =>
    {
        options.SiteTimeZone = ConfigOrDefault(
            builder.Configuration, "Oee:SiteTimeZone", options.SiteTimeZone);
        options.Shifts = ConfigOeeShifts(builder.Configuration);
        options.MachineStateTagIds = ConfigArrayOrDefault(
            builder.Configuration, "Oee:MachineStateTagIds", options.MachineStateTagIds);
        options.TotalPartsTagIds = ConfigArrayOrDefault(
            builder.Configuration, "Oee:TotalPartsTagIds", options.TotalPartsTagIds);
        options.GoodPartsTagIds = ConfigArrayOrDefault(
            builder.Configuration, "Oee:GoodPartsTagIds", options.GoodPartsTagIds);
        options.DefectivePartsTagIds = ConfigArrayOrDefault(
            builder.Configuration, "Oee:DefectivePartsTagIds", options.DefectivePartsTagIds);
        options.IdealCycleTimeTagIds = ConfigArrayOrDefault(
            builder.Configuration, "Oee:IdealCycleTimeTagIds", options.IdealCycleTimeTagIds);

        if (double.TryParse(
                builder.Configuration["Oee:DefaultIdealCycleTimeSeconds"],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var idealCycle))
        {
            options.DefaultIdealCycleTimeSeconds = idealCycle;
        }
        if (double.TryParse(
                builder.Configuration["Oee:StateStaleAfterSeconds"],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var staleAfter))
        {
            options.StateStaleAfterSeconds = staleAfter;
        }
        if (double.TryParse(
                builder.Configuration["Oee:CounterResetMinimumDrop"],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var resetMinimumDrop))
        {
            options.CounterResetMinimumDrop = resetMinimumDrop;
        }
        if (double.TryParse(
                builder.Configuration["Oee:CounterResetDropRatio"],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var resetDropRatio))
        {
            options.CounterResetDropRatio = resetDropRatio;
        }
        if (double.TryParse(
                builder.Configuration["Oee:CounterResetNearZero"],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var resetNearZero))
        {
            options.CounterResetNearZero = resetNearZero;
        }
    });
    builder.Services.AddSingleton<OeeEngine>();
    builder.Services.AddSingleton<IOeeEngine>(provider =>
        provider.GetRequiredService<OeeEngine>());
    builder.Services.AddSingleton<IOeeSnapshotProvider>(provider =>
        provider.GetRequiredService<OeeEngine>());
    builder.Services.AddSingleton<IEnergyEngine, EnergyEngine>();

    // --- Dynamic diagnostics backing both UI and Prometheus scrape callbacks ---
    builder.Services.AddSingleton<DiagnosticsService>();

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

    // --- Historian store-and-forward (explicitly enabled, ACK-based, fail-closed) ---
    builder.Services.AddOptions<SyncOptions>()
        .Bind(builder.Configuration.GetSection(SyncOptions.SectionName))
        .Validate(options => !options.Enabled ||
            (Uri.TryCreate(options.Target, UriKind.Absolute, out var target)
             && target.Scheme is "http" or "https"),
            "Sync:Enabled=true requires an absolute HTTP(S) Sync:Target.")
        .Validate(options => options.MaxAttempts is >= 1 and <= 10,
            "Sync:MaxAttempts must be between 1 and 10.")
        .Validate(options => options.IntervalSeconds > 0,
            "Sync:IntervalSeconds must be positive.")
        .ValidateOnStart();
    builder.Services.AddSingleton<SyncHealthService>();

    var syncEnabled = builder.Configuration.GetValue<bool>($"{SyncOptions.SectionName}:Enabled");
    if (syncEnabled)
    {
        builder.Services.AddHttpClient("StoreAndForward");
        builder.Services.AddSingleton<ISyncTarget>(sp =>
        {
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SyncOptions>>().Value;
            return new HttpStoreAndForwardTarget(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("StoreAndForward"),
                new Uri(options.Target!, UriKind.Absolute),
                options.BearerToken,
                options.MaxAttempts);
        });
        builder.Services.AddSingleton<DataSyncWorker>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<DataSyncWorker>());
    }
    else
    {
        Log.Information("Historian store-and-forward is disabled; no delivery worker is running.");
    }

    // --- Protokol Adaptör Kayıt Defteri (çoklu adaptör yönetimi) ---
    builder.Services.AddSingleton<ProtocolAdapterRegistry>();

    // --- Etiket → adaptör dağıtıcısı (keşif sonrası canlı abonelik yenileme) ---
    builder.Services.AddSingleton<AdapterTagSynchronizer>();

    // --- Adaptör sağlama & tanılama (bağlantı testi, Kaydet & Uygula, zorla yeniden bağlan) ---
    builder.Services.AddSingleton<AdapterProvisioningService>();

    // --- OPC UA sertifika doğrulama politikası (adaptör fabrikasına aktarılır) ---
    // Yapılandırma ANAHTARI TANIMSIZSA: Production'da varsayılan false (güvenli),
    // Development/simülatörde true (kendinden imzalı sertifikalarla çalışma kolaylığı).
    var opcUaAcceptUntrusted =
        !bool.TryParse(builder.Configuration["OpcUa:AcceptUntrustedCertificates"], out var opcAccept)
            ? !builder.Environment.IsProduction()
            : opcAccept;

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

    // --- Çok-cihazlı adaptör mimarisi ---
    // Kalıcı adaptör örnekleri (adapter_instances) + fabrika + yaşam döngüsü yöneticisi.
    // Önceki 3 hardcoded singleton'ın yerini alır; açılışta 3 varsayılan örnekle
    // tohumlanır ve N dinamik cihaz örneği aynı anda yönetilir.
    builder.Services.AddSingleton<IAdapterInstanceRepository, SqliteAdapterInstanceRepository>();
    builder.Services.AddSingleton(sp => new AdapterInstanceFactory(
        sp.GetRequiredService<ILoggerFactory>(), opcUaAcceptUntrusted));
    builder.Services.AddSingleton<AdapterManager>();

    // Otomatik ağ/cihaz keşif motoru (IP aralığı taraması → toplu içe aktarım).
    builder.Services.AddSingleton<AdapterDiscoveryService>();

    // Açılışta örnekleri kayıt defterine yükler, etiketleri dağıtır ve başlatır.
    builder.Services.AddHostedService<AdapterHostedService>();

    var app = builder.Build();

    // --- Ara katman (middleware) sıralaması ---
    // This must be first: the login limiter and downstream audit/logging must see
    // the verified client address, not the shared HAProxy container address.
    app.UseForwardedHeaders();
    app.UseCors();
    app.UseDefaultFiles();
    app.UseStaticFiles();

    // --- Kimlik doğrulama & yetkilendirme ---
    app.UseAuthentication();
    app.UseAuthorization();

    // --- Güvenlik ara katmanları ---
    app.UseSecurityHeaders();    // HSTS, CSP, X-Frame-Options, X-Content-Type-Options
    app.UseRateLimiting();       // IP tabanlı rate limiting (429)
    app.UseHaWriteFence();       // Passive instances reject all state-changing API calls

    // --- Sağlık denetimi uç noktaları (K8s / Docker healthcheck) ---
    app.MapHealthChecks();

    // --- Yönetim/izleme API uç noktaları ---
    app.MapEdgeGatewayApi();
    app.MapScadaApi();
    app.MapAiApi();
    app.MapBackupEndpoints();
    app.MapUserAdminApi();
    app.MapUserDirectoryApi();
    app.MapWorkOrderApi();
    app.MapNotificationApi();
    app.MapAdapterApi();
    app.MapOeeEndpoints();
    app.MapDiagnosticsEndpoints();
    app.MapHaEndpoints();
    app.MapReportingApi();
    app.MapIndustrialAssetApi();

    // --- Prometheus metrik endpoint'i ---
    app.MapMetricsEndpoints();

    // --- SignalR hub endpoint ---
    app.MapHub<EdgeHub>("/hubs/edge")
        .RequireAuthorization(RbacPolicies.RequireViewer);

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

        // Initialize module-owned report tables before HA workers start. Passive
        // instances can then serve report history without issuing DDL while an
        // online replica restore is in progress.
        var reportingRepository = scope.ServiceProvider.GetRequiredService<ReportingRepository>();
        await reportingRepository.InitializeAsync();

        // --- Varsayılan yönetici hesabını tohumla (users tablosu boşsa) ---
        // Kimlik bilgileri Jwt:Username / Jwt:Password'dan alınır. Development'ta
        // parola verilmezse tek seferlik rastgele bir bootstrap parolası üretilir;
        // hiçbir bilinen/demo parola üretim yapılandırmasına gömülmez.
        var userRepo = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        if (await userRepo.CountAsync() == 0)
        {
            var seedUser = string.IsNullOrWhiteSpace(builder.Configuration["Jwt:Username"])
                ? "admin"
                : builder.Configuration["Jwt:Username"]!.Trim();
            var seedPass = builder.Configuration["Jwt:Password"];
            var generatedBootstrapPassword = string.IsNullOrWhiteSpace(seedPass);
            if (generatedBootstrapPassword)
            {
                seedPass = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
            }

            await userRepo.CreateAsync(new EdgeGateway.Core.Models.UserAccount
            {
                Username = seedUser,
                PasswordHash = EdgeGateway.Core.Security.PasswordHasher.Hash(seedPass!),
                FullName = "Administrator",
                Role = "admin",
                Enabled = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });

            if (generatedBootstrapPassword)
            {
                Log.Warning(
                    "Yalnızca Development için tek seferlik bootstrap hesabı oluşturuldu. " +
                    "Kullanıcı: {User}; geçici parola: {Password}. İlk girişte parolayı değiştirin.",
                    seedUser, seedPass);
            }
            else
            {
                Log.Information(
                    "Yönetici bootstrap hesabı '{User}' harici yapılandırmadaki kimlik bilgileriyle oluşturuldu.",
                    seedUser);
            }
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
