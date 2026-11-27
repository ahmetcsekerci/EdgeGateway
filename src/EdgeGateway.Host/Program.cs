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
using EdgeGateway.Host.Modules;
using EdgeGateway.Host.Assets;
using EdgeGateway.Host.Notifications;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Deployment;
using EdgeGateway.Host.HighAvailability;
using EdgeGateway.Host.Reporting;
using EdgeGateway.Host.Workers;
using EdgeGateway.Host.Testing;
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

    var stabilityTestingEnabled = builder.Configuration.GetValue<bool>("StabilityTesting:Enabled");
    var stabilityTestingSecret = builder.Configuration["StabilityTesting:Secret"];
    if (stabilityTestingEnabled && !builder.Environment.IsEnvironment("Testing"))
        throw new InvalidOperationException("StabilityTesting may only be enabled in the Testing environment.");
    if (stabilityTestingEnabled && string.IsNullOrWhiteSpace(stabilityTestingSecret))
        throw new InvalidOperationException("StabilityTesting:Secret is required when the test fixture is enabled.");
    if (stabilityTestingEnabled) builder.Services.AddSingleton<StabilityTestData>();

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
                },
                OnTokenValidated = async context =>
                {
                    var principal = context.Principal;
                    var userIdText = principal?.FindFirst("uid")?.Value;
                    var versionText = principal?.FindFirst("sv")?.Value;
                    var username = principal?.FindFirst("sub")?.Value;
                    if (!long.TryParse(userIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
                        || !long.TryParse(versionText, NumberStyles.None, CultureInfo.InvariantCulture, out var securityVersion)
                        || string.IsNullOrWhiteSpace(username))
                    {
                        context.Fail("Token does not contain a current account security version.");
                        return;
                    }

                    var users = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                    var account = await users.GetByIdAsync(userId, context.HttpContext.RequestAborted);
                    if (account is null
                        || !account.Enabled
                        || account.SecurityVersion != securityVersion
                        || !string.Equals(account.Username, username, StringComparison.OrdinalIgnoreCase)
                        || !RbacRoles.All.Contains(account.Role)
                        || !string.Equals(account.Role, principal!.FindFirst("role")?.Value, StringComparison.Ordinal))
                    {
                        context.Fail("Token has been revoked or the account is no longer authorized.");
                    }
                }
            };
        });

    builder.Services.AddAuthorization();
    builder.Services.AddSingleton(TimeProvider.System);
    // Hosted workers are independent runtime concerns. Starting them concurrently
    // prevents one worker's synchronous pre-await setup from serially delaying
    // Kestrel and the management liveness endpoint.
    builder.Services.Configure<HostOptions>(options => options.ServicesStartConcurrently = true);
    builder.Services.AddHostedService<EdgeGateway.Host.ManagementPlaneActivationService>();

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

    // --- Çalışma zamanı yapılandırması (UI üzerinden güncellenebilir, /data/config.json) ---
    var runtimeConfig = RuntimeConfigStore.LoadEffective(builder.Configuration);
    ProductionSecurityHardening.ValidateRuntime(runtimeConfig, builder.Environment);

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

    // Product services are composed in validated dependency order by the canonical module catalog.
    var moduleCatalog = builder.AddEdgeGatewayModules();

    var app = builder.Build();

    // --- Ara katman (middleware) sıralaması ---
    // This must be first: the login limiter and downstream audit/logging must see
    // the verified client address, not the shared HAProxy container address.
    app.UseForwardedHeaders();
    app.UseProductionHttpsEnforcement();
    // Wrap every downstream response, including static files and authorization
    // short-circuits. Rate limiting must also run before authentication so invalid
    // bearer traffic cannot bypass the bounded protected-route buckets.
    app.UseSecurityHeaders();
    app.UseRateLimiting();
    app.UseCors();
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.Equals("/health/live", StringComparison.OrdinalIgnoreCase))
            context.Response.OnCompleted(static () =>
            {
                EdgeGateway.Host.ManagementPlaneStartup.MarkAvailable();
                return Task.CompletedTask;
            });
        await next();
    });

    // --- Kimlik doğrulama & yetkilendirme ---
    app.UseAuthentication();
    app.UseAuthorization();

    // --- Güvenlik ara katmanları ---
    app.UseHaWriteFence();       // Passive instances reject all state-changing API calls

    // Product endpoints (including health, metrics, and the authenticated live hub)
    // are mapped by their owning modules in the same deterministic order.
    moduleCatalog.MapEndpoints(app);

    if (stabilityTestingEnabled)
    {
        app.MapPost("/__testing/reset", async (HttpContext context, StabilityTestData data, CancellationToken ct) =>
        {
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(context.Request.Headers["X-Stability-Secret"].ToString()),
                    Encoding.UTF8.GetBytes(stabilityTestingSecret!)))
                return Results.NotFound();
            await data.ResetAsync(ct);
            return Results.Ok(new { fixture = "STAB-1", reset = true });
        });
    }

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

    using (var scope = app.Services.CreateScope())
    {
        await DemoAccess.EnsureAccountAsync(
            scope.ServiceProvider.GetRequiredService<IUserRepository>(),
            builder.Configuration, app.Environment);
    }

    Log.Information("EdgeGateway başarıyla başlatıldı.");
    if (stabilityTestingEnabled)
    {
        var markerPath = builder.Configuration["StabilityTesting:LivenessMarkerPath"];
        if (!string.IsNullOrWhiteSpace(markerPath))
            await File.WriteAllTextAsync(markerPath, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
    }
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "EdgeGateway beklenmeyen bir hata nedeniyle başlatılamadı.");
    // Preserve startup failure semantics for systemd, Docker/Kubernetes and CI.
    // Swallowing the exception here makes a failed Production security check look
    // like a clean exit (code 0), preventing reliable restart/alert behavior.
    throw;
}
finally
{
    Log.CloseAndFlush();
}
