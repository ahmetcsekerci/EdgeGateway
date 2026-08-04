using System.Diagnostics;
using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using FluentModbus;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// FluentModbus tabanli, uretime hazir Modbus RTU (RS-485 / RS-232) seri adaptoru.
///
/// Discrete inputs, coils, input registers ve holding registers okumasini destekler.
/// ModbusTcpAdapter ile ayni adres formatini (HR, IR, CO, DI on eki) kullanir;
/// yalnizca tasima katmani seri porta degisir.
///
/// FluentModbus 5.x: ModbusRtuClient, bagli oldugu COM portunun adini alir;
/// baud rate, parity, data bits ve stop bits client uzerinde ayarlanir.
/// </summary>
public sealed class ModbusRtuAdapter : IProtocolAdapter
{
    private readonly ILogger<ModbusRtuAdapter> _logger;
    private ModbusRtuClient? _client;
    private ChannelWriter<TagValue>? _output;
    private CancellationTokenSource? _pollingCts;
    private Task? _pollingTask;
    private int _isPolling;

    // Interlocked ile kullanilabilmesi icin property yerine field
    private long _successfulReadCount;
    private long _failedReadCount;

    // Baglanti parametreleri (AdapterConfiguration.Parameters icinden cozulur)
    private string _portName = "/dev/ttyUSB0";      // Linux RS-485 donusturucu
    private int _baudRate = 19200;
    private System.IO.Ports.Parity _parity = System.IO.Ports.Parity.Even;
    private int _dataBits = 8;
    private System.IO.Ports.StopBits _stopBits = System.IO.Ports.StopBits.One;
    private ModbusEndianness _endianness = ModbusEndianness.BigEndian;
    private byte _unitIdentifier = 1;
    private int _pollIntervalMs = 500;
    private int _timeoutMs = 3000;

    // Eslenmis etiket listesi
    private IReadOnlyList<TagDefinition> _tags = Array.Empty<TagDefinition>();

    public ModbusRtuAdapter(AdapterConfiguration configuration, ILogger<ModbusRtuAdapter> logger)
    {
        Configuration = configuration;
        _logger = logger;
        ParseParameters(configuration.Parameters);
    }

    // -------- IProtocolAdapter --------

    public string InstanceName => Configuration.InstanceName;
    public string AdapterType => "ModbusRtu";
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
            _logger.LogInformation(
                "ModbusRtu '{Name}' baglandi: {Port}@{Baud},{DataBits},{Parity},{StopBits}",
                InstanceName, _portName, _baudRate, _dataBits, _parity, _stopBits);
        }
        catch (Exception ex)
        {
            Health = AdapterHealth.Degraded;
            _logger.LogError(ex, "ModbusRtu '{Name}' baglanti hatasi: {Port}", InstanceName, _portName);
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
            _logger.LogWarning(ex, "ModbusRtu '{Name}' istemci dispose hatasi.", InstanceName);
        }

        Health = AdapterHealth.Stopped;
        _output = null;

        _logger.LogInformation("ModbusRtu '{Name}' durduruldu.", InstanceName);
        return Task.CompletedTask;
    }

    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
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
            _logger.LogInformation("ModbusRtu '{Name}' yeniden baglandi.", InstanceName);
        }
        catch (Exception ex)
        {
            Health = AdapterHealth.Degraded;
            _logger.LogError(ex, "ModbusRtu '{Name}' yeniden baglanamadi.", InstanceName);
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
        _logger.LogInformation(
            "ModbusRtu '{Name}' etiket eslemeleri guncellendi ({Count} etiket).", InstanceName, _tags.Count);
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

        if (parameters.TryGetPropertyValue("PortName", out var n) && n is not null)
            _portName = n.GetValue<string>() ?? "/dev/ttyUSB0";
        if (parameters.TryGetPropertyValue("BaudRate", out var b) && b is not null)
            _baudRate = b.GetValue<int>();
        if (parameters.TryGetPropertyValue("Parity", out var p) && p is not null)
            _parity = Enum.TryParse<System.IO.Ports.Parity>(p.GetValue<string>(), true, out var parity)
                ? parity : System.IO.Ports.Parity.Even;
        if (parameters.TryGetPropertyValue("DataBits", out var d) && d is not null)
            _dataBits = d.GetValue<int>();
        if (parameters.TryGetPropertyValue("StopBits", out var s) && s is not null)
        {
            _stopBits = s.GetValue<string>()?.ToLowerInvariant() switch
            {
                "one" => System.IO.Ports.StopBits.One,
                "two" => System.IO.Ports.StopBits.Two,
                "onepointfive" => System.IO.Ports.StopBits.OnePointFive,
                _ => System.IO.Ports.StopBits.One
            };
        }
        if (parameters.TryGetPropertyValue("Endianness", out var en) && en is not null)
        {
            _endianness = en.GetValue<string>()?.ToLowerInvariant() switch
            {
                "littleendian" or "little" => ModbusEndianness.LittleEndian,
                _ => ModbusEndianness.BigEndian
            };
        }
        if (parameters.TryGetPropertyValue("UnitIdentifier", out var uid) && uid is not null)
            _unitIdentifier = (byte)uid.GetValue<int>();
        if (parameters.TryGetPropertyValue("PollIntervalMs", out var pi) && pi is not null)
            _pollIntervalMs = pi.GetValue<int>();
        if (parameters.TryGetPropertyValue("TimeoutMs", out var to) && to is not null)
            _timeoutMs = to.GetValue<int>();
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        // FluentModbus 5.x: ModbusRtuClient, COM port adini Connect() metoduna alir.
        // Baud rate, parity, stop bits client uzerinde ayarlanir.
        // DataBits ve ModbusEndianness dogrudan client property'si olarak
        // bulunmadigi icin varsayilan degerler kullanilir (8 data bits, BigEndian).
        _client = new ModbusRtuClient
        {
            BaudRate = _baudRate,
            Parity = _parity,
            StopBits = _stopBits,
            ReadTimeout = _timeoutMs,
            WriteTimeout = _timeoutMs,
        };

        await Task.Run(() => _client.Connect(_portName), ct);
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
        _logger.LogInformation(
            "ModbusRtu '{Name}' tarama dongusu basladi (aralik: {Interval}ms).", InstanceName, _pollIntervalMs);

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
                _logger.LogWarning(ex,
                    "ModbusRtu '{Name}' okuma hatasi. Otomatik yeniden baglanma deneniyor...", InstanceName);

                try
                {
                    await ReconnectAsync(CancellationToken.None);
                }
                catch
                {
                    Health = AdapterHealth.Faulted;
                }

                await Task.Delay(Math.Min(_pollIntervalMs, 2000), ct);
                continue;
            }

            if (Health != AdapterHealth.Healthy)
                Health = AdapterHealth.Healthy;

            await Task.Delay(_pollIntervalMs, ct);
        }

        _logger.LogInformation("ModbusRtu '{Name}' tarama dongusu durdu.", InstanceName);
    }

    private async Task PollOnceAsync(IReadOnlyList<TagDefinition> tags, CancellationToken ct)
    {
        if (_client is null)
            throw new InvalidOperationException("Modbus RTU istemcisi bagli degil.");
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
                // Modbus okumasini arka planda yap (senkron API).
                // RTU client'ta da TCP ile ayni 3-argumanli imza kullanilir:
                // (unitIdentifier, startingAddress, quantity)
                var buffer = await Task.Run(() =>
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

                var value = ConvertRaw(buffer, tag.DataType);

                var tagValue = new TagValue(tag.TagId, timestamp, value, Quality.Good);
                await _output.WriteAsync(tagValue, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (ModbusException mex)
            {
                _logger.LogWarning(mex,
                    "ModbusRtu '{Name}' TagId={TagId} Adres={Addr}: Modbus protokol hatasi.",
                    InstanceName, tag.TagId, tag.Address);

                var errorValue = new TagValue(tag.TagId, timestamp, 0.0, Quality.Bad);
                await _output.WriteAsync(errorValue, ct);
            }
            catch (TimeoutException tex)
            {
                _logger.LogWarning(tex,
                    "ModbusRtu '{Name}' TagId={TagId} Adres={Addr}: Seri port zaman asimi.",
                    InstanceName, tag.TagId, tag.Address);

                var errorValue = new TagValue(tag.TagId, timestamp, 0.0, Quality.Bad);
                await _output.WriteAsync(errorValue, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "ModbusRtu '{Name}' TagId={TagId} Adres={Addr} okuma basarisiz.",
                    InstanceName, tag.TagId, tag.Address);
                throw;
            }
        }
    }

    // ------ Adres ayristirma yardimcilari ------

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
        // Format: HR40001 → register 0 (zero-based)
        var span = address.AsSpan();
        var numericPart = span.Length > 2 ? span[2..] : span;
        if (int.TryParse(numericPart, out var raw))
        {
            return raw >= 40001 ? raw - 40001 : raw;
        }
        return 0;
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
            "bool" when data.Length >= 1 =>
                data[0] != 0x00 ? 1.0 : 0.0,
            _ when data.Length >= 2 =>
                (data[0] << 8) | data[1],
            _ => 0.0
        };
    }
}