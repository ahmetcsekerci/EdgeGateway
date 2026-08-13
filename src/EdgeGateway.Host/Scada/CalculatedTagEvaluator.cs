using System.Collections.Concurrent;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Scada;

/// <summary>
/// Hesaplanan (türetilmiş) etiket motoru.
///
/// SCADA standardı gereği türetilmiş değerler ARAYÜZDE değil, veri hattında
/// hesaplanır. Böylece hesaplanan etiket fiziksel etiketle birebir aynı
/// muameleyi görür: SQLite geçmişine yazılır, alarm motoru tarafından
/// değerlendirilir ve SignalR ile yayınlanır.
///
/// Çalışma biçimi:
///   1. Fiziksel bir etiket değeri geldiğinde, o etikete BAĞIMLI hesaplanan
///      etiketler bulunur (ters bağımlılık indeksi ile O(1)).
///   2. Formül, tüm bağımlılıkların son bilinen değerleriyle değerlendirilir.
///   3. Sonuç yeni bir <see cref="TagValue"/> olarak hatta geri beslenir.
///
/// Zincirleme (hesaplanan → hesaplanan) desteklenir; döngüler
/// <see cref="ReloadAsync"/> sırasında tespit edilip devre dışı bırakılır.
/// </summary>
public sealed class CalculatedTagEvaluator
{
    /// <summary>Zincirleme değerlendirmede azami derinlik (sonsuz döngü emniyeti).</summary>
    private const int MaxCascadeDepth = 8;

    private readonly ITagRepository _tags;
    private readonly ILogger<CalculatedTagEvaluator> _logger;

    /// <summary>Son bilinen tüm etiket değerleri (fiziksel + hesaplanan).</summary>
    private readonly ConcurrentDictionary<string, double> _values = new(StringComparer.Ordinal);

    /// <summary>Hesaplanan etiket tanımları: TagId → tanım.</summary>
    private volatile Dictionary<string, CalculatedTag> _calculated = new(StringComparer.Ordinal);

    /// <summary>Ters indeks: kaynak etiket → onu kullanan hesaplanan etiketler.</summary>
    private volatile Dictionary<string, List<string>> _dependents = new(StringComparer.Ordinal);

    public CalculatedTagEvaluator(ITagRepository tags, ILogger<CalculatedTagEvaluator> logger)
    {
        _tags = tags;
        _logger = logger;
    }

    private sealed class CalculatedTag
    {
        public required string TagId { get; init; }
        public required string Expression { get; init; }
        public required IReadOnlyList<string> Dependencies { get; init; }
        public bool Disabled { get; set; }

        /// <summary>Ard arda hata sayısı — gürültüyü kesmek için loglama kısılır.</summary>
        public int ConsecutiveErrors { get; set; }
    }

    /// <summary>Şu an tanımlı hesaplanan etiket sayısı.</summary>
    public int Count => _calculated.Count;

    /// <summary>
    /// Hesaplanan etiket tanımlarını veritabanından yeniden yükler ve
    /// bağımlılık grafiğini kurar. Döngüsel bağımlılıklar devre dışı bırakılır.
    /// </summary>
    public async Task ReloadAsync(CancellationToken ct = default)
    {
        var all = await _tags.GetAllAsync(ct);

        var calculated = new Dictionary<string, CalculatedTag>(StringComparer.Ordinal);
        foreach (var tag in all)
        {
            if (!tag.IsCalculated || !tag.Enabled || string.IsNullOrWhiteSpace(tag.Expression))
            {
                continue;
            }

            calculated[tag.TagId] = new CalculatedTag
            {
                TagId = tag.TagId,
                Expression = tag.Expression,
                Dependencies = ExpressionEvaluator.ExtractTagReferences(tag.Expression),
            };
        }

        // --- Döngü tespiti (DFS, üç renkli) ---
        var state = new Dictionary<string, int>(StringComparer.Ordinal); // 0=beyaz 1=gri 2=siyah
        var cyclic = new HashSet<string>(StringComparer.Ordinal);

        bool HasCycle(string tagId)
        {
            if (!calculated.ContainsKey(tagId)) return false; // fiziksel etiket — yaprak
            if (state.TryGetValue(tagId, out var s))
            {
                if (s == 1) return true;  // gri düğüme geri dönüş = döngü
                if (s == 2) return false;
            }

            state[tagId] = 1;
            foreach (var dep in calculated[tagId].Dependencies)
            {
                if (HasCycle(dep))
                {
                    cyclic.Add(tagId);
                    state[tagId] = 2;
                    return true;
                }
            }
            state[tagId] = 2;
            return false;
        }

        foreach (var tagId in calculated.Keys.ToList())
        {
            if (HasCycle(tagId))
            {
                cyclic.Add(tagId);
            }
        }

        foreach (var tagId in cyclic)
        {
            calculated[tagId].Disabled = true;
            _logger.LogError(
                "Hesaplanan etiket '{TagId}' DÖNGÜSEL bağımlılık içeriyor; devre dışı bırakıldı.",
                tagId);
        }

        // --- Ters bağımlılık indeksi ---
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var calc in calculated.Values)
        {
            if (calc.Disabled) continue;

            foreach (var dep in calc.Dependencies)
            {
                if (!dependents.TryGetValue(dep, out var list))
                {
                    list = new List<string>();
                    dependents[dep] = list;
                }
                if (!list.Contains(calc.TagId, StringComparer.Ordinal))
                {
                    list.Add(calc.TagId);
                }
            }
        }

        _calculated = calculated;
        _dependents = dependents;

        _logger.LogInformation(
            "Hesaplanan etiketler yüklendi: {Count} tanım ({Disabled} devre dışı), {Sources} kaynak etiket izleniyor.",
            calculated.Count, cyclic.Count, dependents.Count);
    }

    /// <summary>
    /// Bir etiket değeri geldiğinde çağrılır. Bu değere bağımlı hesaplanan
    /// etiketleri değerlendirir ve üretilen yeni değerleri döndürür.
    /// Dönen değerler çağıran tarafından hattın geri kalanına (geçmiş, alarm,
    /// SignalR) beslenmelidir.
    /// </summary>
    public IReadOnlyList<TagValue> OnTagValue(in TagValue value)
    {
        // Son bilinen değeri güncelle — kaliteden bağımsız olarak formüller
        // yalnızca iyi kaliteli veriyle beslenmelidir.
        if (value.Quality == Quality.Good)
        {
            _values[value.TagId] = value.Value;
        }
        else
        {
            return Array.Empty<TagValue>();
        }

        var dependents = _dependents;
        if (dependents.Count == 0 || !dependents.ContainsKey(value.TagId))
        {
            return Array.Empty<TagValue>();
        }

        var produced = new List<TagValue>();
        Cascade(value.TagId, value.Timestamp, produced, depth: 0);
        return produced;
    }

    /// <summary>
    /// Kaynak etikete bağımlı hesaplanan etiketleri değerlendirir ve
    /// gerekiyorsa zincirleme olarak onlara bağımlı olanları da tetikler.
    /// </summary>
    private void Cascade(string sourceTagId, DateTimeOffset timestamp, List<TagValue> produced, int depth)
    {
        if (depth >= MaxCascadeDepth)
        {
            _logger.LogWarning(
                "Hesaplanan etiket zinciri {Depth} derinliği aştı ('{Source}'); daha fazla ilerlenmiyor.",
                MaxCascadeDepth, sourceTagId);
            return;
        }

        if (!_dependents.TryGetValue(sourceTagId, out var dependentIds))
        {
            return;
        }

        var calculated = _calculated;

        foreach (var calcId in dependentIds)
        {
            if (!calculated.TryGetValue(calcId, out var calc) || calc.Disabled)
            {
                continue;
            }

            // Tüm bağımlılıkların değeri hazır mı?
            var inputs = new Dictionary<string, double>(calc.Dependencies.Count, StringComparer.Ordinal);
            var ready = true;
            foreach (var dep in calc.Dependencies)
            {
                if (!_values.TryGetValue(dep, out var depValue))
                {
                    ready = false;
                    break;
                }
                inputs[dep] = depValue;
            }

            if (!ready)
            {
                // Henüz tüm girdiler gelmemiş — sessizce bekle (açılışta normaldir).
                continue;
            }

            var result = ExpressionEvaluator.Evaluate(calc.Expression, inputs);

            if (!result.Success)
            {
                calc.ConsecutiveErrors++;
                // İlk hatada ve her 100 hatada bir logla (log seli olmasın).
                if (calc.ConsecutiveErrors == 1 || calc.ConsecutiveErrors % 100 == 0)
                {
                    _logger.LogWarning(
                        "Hesaplanan etiket '{TagId}' değerlendirilemedi ({Count}. kez): {Error}",
                        calc.TagId, calc.ConsecutiveErrors, result.Error);
                }
                continue;
            }

            calc.ConsecutiveErrors = 0;

            // Kaynak zaman damgasını koru — türetilmiş değer, girdisiyle aynı ana aittir.
            var derived = new TagValue(calc.TagId, timestamp, result.Value, Quality.Good);
            _values[calc.TagId] = result.Value;
            produced.Add(derived);

            // Bu hesaplanan etikete bağımlı başkaları varsa zinciri sürdür.
            Cascade(calc.TagId, timestamp, produced, depth + 1);
        }
    }

    /// <summary>
    /// Bir ifadeyi mevcut canlı değerlerle test eder (UI "Test Et" düğmesi).
    /// </summary>
    public ExpressionTestResult Test(string expression)
    {
        var refs = ExpressionEvaluator.ExtractTagReferences(expression);

        var inputs = new Dictionary<string, double>(StringComparer.Ordinal);
        var missing = new List<string>();

        foreach (var r in refs)
        {
            if (_values.TryGetValue(r, out var v)) inputs[r] = v;
            else missing.Add(r);
        }

        // Sözdizimi her hâlükârda doğrulanır.
        var syntax = ExpressionEvaluator.Validate(expression);
        if (!syntax.Success)
        {
            return new ExpressionTestResult
            {
                Valid = false,
                Error = syntax.Error,
                ReferencedTags = refs.ToList(),
                MissingTags = missing,
            };
        }

        if (missing.Count > 0)
        {
            return new ExpressionTestResult
            {
                Valid = true,
                Evaluated = false,
                Error = $"Şu etiketler için canlı değer yok: {string.Join(", ", missing)}",
                ReferencedTags = refs.ToList(),
                MissingTags = missing,
            };
        }

        var result = ExpressionEvaluator.Evaluate(expression, inputs);
        return new ExpressionTestResult
        {
            Valid = result.Success,
            Evaluated = result.Success,
            Value = result.Success ? result.Value : 0,
            Error = result.Error,
            ReferencedTags = refs.ToList(),
            MissingTags = missing,
            Inputs = inputs.Select(kv => new TagInputValue { TagId = kv.Key, Value = kv.Value }).ToList(),
        };
    }
}

/// <summary>İfade test sonucu (UI'ya döner).</summary>
public sealed class ExpressionTestResult
{
    /// <summary>Sözdizimi geçerli mi?</summary>
    public bool Valid { get; set; }

    /// <summary>Gerçek değerlerle hesaplanabildi mi?</summary>
    public bool Evaluated { get; set; }

    public double Value { get; set; }
    public string? Error { get; set; }

    public List<string> ReferencedTags { get; set; } = new();
    public List<string> MissingTags { get; set; } = new();
    public List<TagInputValue> Inputs { get; set; } = new();
}

/// <summary>Test sırasında kullanılan girdi değeri.</summary>
public sealed class TagInputValue
{
    public string TagId { get; set; } = string.Empty;
    public double Value { get; set; }
}

/// <summary>Açılışta hesaplanan etiketleri yükleyen barındırılan servis.</summary>
public sealed class CalculatedTagBootstrap : BackgroundService
{
    private readonly CalculatedTagEvaluator _evaluator;
    private readonly ILogger<CalculatedTagBootstrap> _logger;

    public CalculatedTagBootstrap(
        CalculatedTagEvaluator evaluator,
        ILogger<CalculatedTagBootstrap> logger)
    {
        _evaluator = evaluator;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(1000, stoppingToken);
        try
        {
            await _evaluator.ReloadAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Hesaplanan etiketler açılışta yüklenemedi.");
        }
    }
}
