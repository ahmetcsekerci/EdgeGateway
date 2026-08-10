using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using FluentModbus;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// FluentModbus tabanli, uretime hazir Modbus TCP istemci adaptoru.
/// Discrete inputs, coils, input registers ve holding registers okumasini destekler.
/// </summary>
public sealed class ModbusTcpAdapter : IProtocolAdapter
{
    private readonly ILogger<ModbusTcpAdapter> _logger;
    private ModbusTcpClient? _client;
    private ChannelWriter<TagValue>? _output;
    private CancellationTokenSource? _pollingCts;
    private Task? _pollingTask;
    private int _isPolling;

    // FluentModbus istemcisi thread-safe değildir; okuma (tarama döngüsü) ile
    // yazma (kontrol komutu) aynı TCP oturumunu paylaştığından tüm I/O bu
    // semaforla seri hâle getirilir.
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    // Yeniden bağlanma üstel geri çekilmesi (OpcUaAdapter ile eşdeğer):
    // 1s → ×2 → 30s tavan. Başarılı okumada tekrar 1s'e sıfırlanır. Böylece
    // erişilemeyen bir cihaz sürekli agresif yeniden bağlanma denemesiyle
    // ağ geçidini ve ağı yormaz.
    private const int ReconnectInitialDelayMs = 1000;
    private const int ReconnectMaxDelayMs = 30_000;
    private const double ReconnectBackoffMultiplier = 2.0;
    private int _reconnectDelayMs = ReconnectInitialDelayMs;

    // Interlocked ile kullanilabilmesi icin property yerine field
    private long _successfulReadCount;
    private long _failedReadCount;

    // Baglanti parametreleri (AdapterConfiguration.Parameters icinden cozulur)
    private string _host = "127.0.0.1";
    private int _port = 502;
    private byte _unitIdentifier = 1;
    private int _pollIntervalMs = 500;
    private int _timeoutMs = 3000;

    // Eslenmis etiket listesi
    private IReadOnlyList<TagDefinition> _tags = Array.Empty<TagDefinition>();

    public ModbusTcpAdapter(AdapterConfiguration configuration, ILogger<ModbusTcpAdapter> logger)
    {
        Configuration = configuration;
        _logger = logger;
        ParseParameters(configuration.Parameters);
    }

    // -------- IProtocolAdapter --------

    public string InstanceName => Configuration.InstanceName;
    public string AdapterType => "ModbusTcp";
    public AdapterHealth Health { get; private set; } = AdapterHealth.Stopped;
    public DateTime? LastSuccessfulRead { get; private set; }
    public long SuccessfulReadCount => Interlocked.Read(ref _successfulReadCount);
    public long FailedReadCount => Interlocked.Read(ref _failedReadCount);
    public AdapterConfiguration Configuration { get; }

    // -------- Yasam dongusu --------

    public async Task StartAsync(ChannelWriter<TagValue> output, CancellationToken cancellationToken = default)
    {
        _output = output;

        try
        {
            await ConnectAsync(cancellationToken);
            Health = AdapterHealth.Healthy;
            _logger.LogInformation("ModbusTcp '{Name}' baglandi: {Host}:{Port}", InstanceName, _host, _port);
        }
        catch (Exception ex)
        {
            Health = AdapterHealth.Degraded;
            _logger.LogError(ex, "ModbusTcp '{Name}' baglanti hatasi: {Host}:{Port}", InstanceName, _host, _port);
        }

        if (!cancellationToken.IsCancellationRequested)
        {
            var cfgTags = Configuration.Tags;
            _tags = cfgTags is not null ? new List<TagDefinition>(cfgTags).AsReadOnly() : Array.Empty<TagDefinition>();
            StartPolling();
        }
    }

    public Task StopAsync()
    {
        StopPolling();

        try
        {
            _client?.Dispose();
            _client = null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ModbusTcp '{Name}' istemci dispose hatasi.", InstanceName);
        }

        Health = AdapterHealth.Stopped;
        _output = null;

        _logger.LogInformation("ModbusTcp '{Name}' durduruldu.", InstanceName);
        return Task.CompletedTask;
    }

    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        // Yeniden bağlanırken güncel parametreleri (Host/Port/UnitId/PollInterval) yeniden
        // oku — böylece "Kaydet & Uygula" adaptörü yeniden yaratmadan yeni IP/portu uygular.
        ParseParameters(Configuration.Parameters);

        StopPolling();

        try
        {
            _client?.Dispose();
            _client = null;
        }
        catch { /* yut */ }

        try
        {
            await ConnectAsync(cancellationToken);
            Health = AdapterHealth.Healthy;
            _logger.LogInformation("ModbusTcp '{Name}' yeniden baglandi.", InstanceName);
        }
        catch (Exception ex)
        {
            Health = AdapterHealth.Degraded;
            _logger.LogError(ex, "ModbusTcp '{Name}' yeniden baglanamadi.", InstanceName);
        }

        if (_output is not null)
        {
            StartPolling();
        }
    }

    public Task UpdateTagMappingsAsync(IReadOnlyList<TagDefinition> tags, CancellationToken cancellationToken = default)
    {
        StopPolling();
        _tags = tags;
        if (_output is not null)
        {
            StartPolling();
        }
        _logger.LogInformation("ModbusTcp '{Name}' etiket eslemeleri guncellendi ({Count} etiket).", InstanceName, _tags.Count);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }

    // -------- Ozel metotlar --------

    private void ParseParameters(System.Text.Json.Nodes.JsonObject? parameters)
    {
        if (parameters is null) return;

        if (parameters.TryGetPropertyValue("Host", out var hostNode) && hostNode is not null)
            _host = hostNode.GetValue<string>() ?? "127.0.0.1";
        if (parameters.TryGetPropertyValue("Port", out var portNode) && portNode is not null)
            _port = portNode.GetValue<int>();
        if (parameters.TryGetPropertyValue("UnitIdentifier", out var uidNode) && uidNode is not null)
            _unitIdentifier = (byte)uidNode.GetValue<int>();
        if (parameters.TryGetPropertyValue("PollIntervalMs", out var pollNode) && pollNode is not null)
            _pollIntervalMs = pollNode.GetValue<int>();
        if (parameters.TryGetPropertyValue("TimeoutMs", out var timeoutNode) && timeoutNode is not null)
            _timeoutMs = timeoutNode.GetValue<int>();
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        _client = new ModbusTcpClient
        {
            ConnectTimeout = _timeoutMs,
            ReadTimeout = _timeoutMs,
            WriteTimeout = _timeoutMs,
        };

        // Konteyner/DNS adlarını çöz (FluentModbus string aşırı yüklemesi yalnızca
        // sayısal IP kabul eder — "modbus-sim" gibi adlar için IPEndPoint gerekir).
        var endpoint = ModbusEndpoint.Resolve(_host, _port);
        await Task.Run(() => _client.Connect(endpoint), ct);
    }

    private void StartPolling()
    {
        if (Interlocked.CompareExchange(ref _isPolling, 1, 0) != 0)
            return;

        _pollingCts = new CancellationTokenSource();
        _pollingTask = PollingLoopAsync(_pollingCts.Token);
    }

    private void StopPolling()
    {
        if (Interlocked.CompareExchange(ref _isPolling, 0, 1) != 1)
            return;

        try { _pollingCts?.Cancel(); } catch { /* yut */ }

        if (_pollingTask is not null)
        {
            try { _pollingTask.Wait(TimeSpan.FromSeconds(5)); } catch { /* yut */ }
        }

        _pollingCts?.Dispose();
        _pollingCts = null;
        _pollingTask = null;
    }

    private async Task PollingLoopAsync(CancellationToken ct)
    {
        _logger.LogInformation("ModbusTcp '{Name}' tarama dongusu basladi (aralik: {Interval}ms).", InstanceName, _pollIntervalMs);

        while (!ct.IsCancellationRequested)
        {
            var tags = _tags;
            if (tags.Count == 0)
            {
                await Task.Delay(_pollIntervalMs, ct);
                continue;
            }

            try
            {
                await PollOnceAsync(tags, ct);
                LastSuccessfulRead = DateTime.UtcNow;
                Interlocked.Increment(ref _successfulReadCount);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _failedReadCount);
                Health = AdapterHealth.Degraded;
                _logger.LogWarning(ex, "ModbusTcp '{Name}' okuma hatasi. Otomatik yeniden baglanma deneniyor...", InstanceName);

                try
                {
                    await ReconnectAsync(CancellationToken.None);
                }
                catch
                {
                    Health = AdapterHealth.Faulted;
                }

                // Üstel geri çekilme: her ardışık başarısızlıkta bekleme süresi büyür.
                await Task.Delay(_reconnectDelayMs, ct);
                _reconnectDelayMs = (int)Math.Min(
                    _reconnectDelayMs * ReconnectBackoffMultiplier, ReconnectMaxDelayMs);
                continue;
            }

            // Başarılı okuma → geri çekilme penceresini sıfırla.
            _reconnectDelayMs = ReconnectInitialDelayMs;
            if (Health != AdapterHealth.Healthy)
                Health = AdapterHealth.Healthy;

            await Task.Delay(_pollIntervalMs, ct);
        }

        _logger.LogInformation("ModbusTcp '{Name}' tarama dongusu durdu.", InstanceName);
    }

    private async Task PollOnceAsync(IReadOnlyList<TagDefinition> tags, CancellationToken ct)
    {
        if (_client is null || !_client.IsConnected)
            throw new InvalidOperationException("Modbus istemcisi bagli degil.");
        if (_output is null)
            throw new InvalidOperationException("Cikis kanali atanmamis.");

        var timestamp = DateTimeOffset.UtcNow;

        foreach (var tag in tags)
        {
            if (string.IsNullOrWhiteSpace(tag.Address)) continue;

            var registerType = ParseRegisterType(tag.Address);
            var address = ParseAddress(tag.Address);
            var length = tag.DataType?.ToLowerInvariant() switch
            {
                "float" or "int32" or "uint32" => 2,
                "double" or "int64" or "uint64" => 4,
                _ => 1
            };

            try
            {
                // Modbus okumasini arka planda yap (senkron API) — I/O kilidi altında.
                await _ioLock.WaitAsync(ct);
                byte[] buffer;
                try
                {
                    buffer = await Task.Run(() =>
                    {
                        return registerType switch
                        {
                            ModbusRegisterType.HoldingRegister =>
                                _client.ReadHoldingRegisters(_unitIdentifier, (ushort)address, (ushort)length).ToArray(),
                            ModbusRegisterType.InputRegister =>
                                _client.ReadInputRegisters(_unitIdentifier, (ushort)address, (ushort)length).ToArray(),
                            ModbusRegisterType.Coil =>
                                _client.ReadCoils(_unitIdentifier, (ushort)address, (ushort)length).ToArray(),
                            ModbusRegisterType.DiscreteInput =>
                                _client.ReadDiscreteInputs(_unitIdentifier, (ushort)address, (ushort)length).ToArray(),
                            _ => Array.Empty<byte>()
                        };
                    }, ct);
                }
                finally
                {
                    _ioLock.Release();
                }

                var value = ConvertRaw(buffer, tag.DataType);

                var tagValue = new TagValue(tag.TagId, timestamp, value, Quality.Good);
                await _output.WriteAsync(tagValue, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (FluentModbus.ModbusException mex)
            {
                _logger.LogWarning(mex, "ModbusTcp '{Name}' TagId={TagId} Adres={Addr}: Modbus protokol hatasi.",
                    InstanceName, tag.TagId, tag.Address);

                var errorValue = new TagValue(tag.TagId, timestamp, 0.0, Quality.Bad);
                await _output.WriteAsync(errorValue, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ModbusTcp '{Name}' TagId={TagId} Adres={Addr} okuma basarisiz.",
                    InstanceName, tag.TagId, tag.Address);
                throw;
            }
        }
    }

    /// <summary>
    /// Tek bir holding register (HR) veya coil (CO) yazar. Input register / discrete
    /// input salt okunurdur. I/O kilidi altında yürütülür (tarama döngüsüyle çakışmaz).
    /// </summary>
    public async Task<(bool Success, double? OldValue, string? Error)> WriteRegisterAsync(
        string address, double value, CancellationToken ct = default)
    {
        if (_client is null || !_client.IsConnected)
        {
            return (false, null, "Modbus istemcisi bağlı değil.");
        }

        var regType = ParseRegisterType(address);
        if (regType is ModbusRegisterType.InputRegister or ModbusRegisterType.DiscreteInput)
        {
            return (false, null, $"'{address}' salt okunur bir Modbus alanıdır (input register / discrete input).");
        }

        var reg = ParseAddress(address);

        await _ioLock.WaitAsync(ct);
        try
        {
            await Task.Run(() =>
            {
                if (regType == ModbusRegisterType.Coil)
                {
                    _client.WriteSingleCoil(_unitIdentifier, reg, value != 0);
                }
                else
                {
                    // 16-bit holding register: 0..65535 aralığına kırp, bit desenini yaz.
                    var clamped = (ushort)Math.Clamp(Math.Round(value), 0, 65535);
                    _client.WriteSingleRegister(_unitIdentifier, reg, unchecked((short)clamped));
                }
            }, ct);
            return (true, null, null);
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    // ------ Adres ayrıstırma yardimcilari ------

    private enum ModbusRegisterType { HoldingRegister, InputRegister, Coil, DiscreteInput }

    private static ModbusRegisterType ParseRegisterType(string address)
    {
        return address.AsSpan() switch
        {
            _ when address.StartsWith("HR", StringComparison.OrdinalIgnoreCase) => ModbusRegisterType.HoldingRegister,
            _ when address.StartsWith("IR", StringComparison.OrdinalIgnoreCase) => ModbusRegisterType.InputRegister,
            _ when address.StartsWith("CO", StringComparison.OrdinalIgnoreCase) => ModbusRegisterType.Coil,
            _ when address.StartsWith("DI", StringComparison.OrdinalIgnoreCase) => ModbusRegisterType.DiscreteInput,
            _ => ModbusRegisterType.HoldingRegister
        };
    }

    private static int ParseAddress(string address)
    {
        // Hem "HR40001" (harf önekli) hem de discovery/DB'nin ürettiği "40001"
        // (öneksiz) biçimini destekler. ÖNCEKI sürüm sabit 2 karakter atıyordu;
        // bu, öneksiz "40001" için yanlış register (offset 1) okumasına yol açıyordu.
        var trimmed = address.Trim();

        // Baştaki harf önekini (HR/IR/CO/DI) atla, sayısal kısmı al.
        var start = 0;
        while (start < trimmed.Length && !char.IsDigit(trimmed[start]))
        {
            start++;
        }

        if (!int.TryParse(trimmed.AsSpan(start), out var raw))
        {
            return 0;
        }

        // Modbus 4xxxx/3xxxx/1xxxx/0xxxx gösterimi → blok içi 0-tabanlı ofset.
        return raw switch
        {
            >= 40001 => raw - 40001,  // holding registers
            >= 30001 => raw - 30001,  // input registers
            >= 10001 => raw - 10001,  // discrete inputs
            _ => raw                  // coils / zaten 0-tabanlı
        };
    }

    private static double ConvertRaw(byte[] data, string? dataType)
    {
        return dataType?.ToLowerInvariant() switch
        {
            "float" when data.Length >= 4 =>
                BitConverter.ToSingle(new byte[] { data[1], data[0], data[3], data[2] }),
            "int16" when data.Length >= 2 =>
                (short)((data[0] << 8) | data[1]),
            "uint16" when data.Length >= 2 =>
                (ushort)((data[0] << 8) | data[1]),
            "int32" when data.Length >= 4 =>
                (data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3],
            "uint32" when data.Length >= 4 =>
                (uint)((data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3]),
            _ when data.Length >= 2 =>
                (data[0] << 8) | data[1],
            _ => 0.0
        };
    }
}