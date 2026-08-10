using System.Diagnostics;
using System.Text.Json;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Ai;

/// <summary>
/// "Create with AI" motorunun düzenleyicisi.
///
/// Akış:
///   1. Etiketleri oku ve sınıflandır (odak moduna göre süz).
///   2. DeepSeek yapılandırılmışsa modeli çağır.
///   3. Yanıtı DOĞRULA (şema + gerçek etiket listesi + geometri).
///   4. Model yoksa / başarısızsa / çıktı kullanılamazsa sezgisel motora düş.
///   5. İstenirse sayfaları scada_layouts tablosuna yaz.
///
/// Bu sıralamanın amacı: düğme HER ZAMAN geçerli bir düzen üretsin.
/// </summary>
public sealed class AiLayoutGeneratorService
{
    private readonly ITagRepository _tags;
    private readonly IScadaLayoutRepository _layouts;
    private readonly DeepSeekClient _llm;
    private readonly ILogger<AiLayoutGeneratorService> _logger;

    public AiLayoutGeneratorService(
        ITagRepository tags,
        IScadaLayoutRepository layouts,
        DeepSeekClient llm,
        ILogger<AiLayoutGeneratorService> logger)
    {
        _tags = tags;
        _layouts = layouts;
        _llm = llm;
        _logger = logger;
    }

    /// <summary>AI motorunun mevcut durumu (UI'da göstermek için).</summary>
    public (bool LlmConfigured, string Model) Status => (_llm.IsConfigured, _llm.ModelName);

    public async Task<AiGenerateResponse> GenerateAsync(
        string layoutType,
        AiGenerateRequest request,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var warnings = new List<string>();

        // Odak/sayfa takma adlarını kanonik değere sabitle (analytics→power, multipage→multi).
        request.FocusMode = AiFocusModes.Normalize(request.FocusMode);
        request.PageTarget = AiPageTargets.Normalize(request.PageTarget);

        // --- 1. Etiketler ---
        var all = await _tags.GetAllAsync(ct);
        var enabled = all.Where(t => t.Enabled).ToList();

        var classified = TagClassifier.ClassifyAll(enabled);
        var focused = TagClassifier.ApplyFocus(classified, request.FocusMode);

        if (focused.Count == 0)
        {
            // Odak hiçbir şey bırakmadıysa tüm etiketlere dön — boş ekran üretme.
            if (classified.Count > 0)
            {
                warnings.Add($"'{request.FocusMode}' odağı hiçbir etiketle eşleşmedi; tüm etiketler kullanıldı.");
                focused = classified;
            }
            else
            {
                return new AiGenerateResponse
                {
                    Type = layoutType,
                    Engine = "none",
                    Notice = "Hiç etkin etiket yok. Önce Tags sayfasından etiket keşfedip içe aktarın.",
                    ElapsedMs = sw.ElapsedMilliseconds,
                };
            }
        }

        var knownIds = focused.Select(t => t.TagId).ToList();

        // --- 2/3. LLM (varsa) ---
        List<AiPage>? pages = null;
        var engine = "heuristic";
        string? model = null;
        string? notice = null;

        if (_llm.IsConfigured)
        {
            var llmResult = await _llm.GenerateLayoutAsync(
                focused, layoutType, request.FocusMode, request.PageTarget, ct);

            if (llmResult.Success && llmResult.Content is not null)
            {
                var validated = AiLayoutValidator.ParseAndValidate(
                    llmResult.Content, layoutType, knownIds, warnings);

                if (validated is { HasUsableContent: true })
                {
                    pages = validated.Pages;
                    engine = "deepseek";
                    model = llmResult.Model;
                    _logger.LogInformation(
                        "AI düzen üretildi (DeepSeek): {Pages} sayfa, {Widgets} widget.",
                        pages.Count, pages.Sum(p => p.Widgets.Count));
                }
                else
                {
                    notice = "Model yanıtı doğrulamayı geçemedi; kural tabanlı motora geçildi.";
                    _logger.LogWarning("LLM çıktısı doğrulanamadı, sezgisel motora düşülüyor.");
                }
            }
            else
            {
                notice = $"LLM kullanılamadı ({llmResult.Error}); kural tabanlı motor kullanıldı.";
                _logger.LogWarning("LLM çağrısı başarısız: {Error}", llmResult.Error);
            }
        }
        else
        {
            notice = "DeepSeek API anahtarı yapılandırılmamış (DEEPSEEK_API_KEY); " +
                     "kural tabanlı düzen motoru kullanıldı.";
        }

        // --- 4. Sezgisel geri düşüş ---
        pages ??= layoutType == "executive_dashboard"
            ? HeuristicLayoutGenerator.GenerateDashboard(focused, request.PageTarget)
            : HeuristicLayoutGenerator.GenerateScada(focused, request.PageTarget);

        if (pages.Count == 0)
        {
            return new AiGenerateResponse
            {
                Type = layoutType,
                Engine = engine,
                Notice = "Düzen üretilemedi.",
                TagsConsidered = focused.Count,
                ElapsedMs = sw.ElapsedMilliseconds,
                Warnings = warnings,
            };
        }

        // --- 4b. Tam kapsama telafisi ---
        // "Complete" odakta HİÇBİR etiket dışarıda kalamaz. Model (veya sezgisel motor)
        // bazı etiketleri atlamışsa, atlananlar kural tabanlı motorla ek sayfalara
        // yerleştirilir. Tek-ekran (single) sözleşmesi 1 sayfa olduğundan buna dâhil değildir.
        if (request.FocusMode == AiFocusModes.Complete && request.PageTarget != AiPageTargets.Single)
        {
            var placed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var w in pages.SelectMany(p => p.Widgets))
            {
                if (!string.IsNullOrEmpty(w.TagId)) placed.Add(w.TagId);
                foreach (var id in w.TagIds) placed.Add(id);
            }

            var missing = focused.Where(t => !placed.Contains(t.TagId)).ToList();
            if (missing.Count > 0)
            {
                var extra = layoutType == "executive_dashboard"
                    ? HeuristicLayoutGenerator.GenerateDashboard(missing, AiPageTargets.Auto)
                    : HeuristicLayoutGenerator.GenerateScada(missing, AiPageTargets.Auto);

                pages.AddRange(extra);
                HeuristicLayoutGenerator.EnsureUniquePageNames(pages);
                warnings.Add(
                    $"Tam kapsama: atlanan {missing.Count} etiket ek sayfalara yerleştirildi (0 etiket dışarıda).");
                _logger.LogInformation(
                    "AI tam kapsama telafisi: {Count} eksik etiket {Pages} ek sayfaya eklendi.",
                    missing.Count, extra.Count);
            }
        }

        var response = new AiGenerateResponse
        {
            Type = layoutType,
            Pages = pages,
            Engine = engine,
            Model = model,
            Notice = notice,
            TagsConsidered = focused.Count,
            WidgetsPlaced = pages.Sum(p => p.Widgets.Count),
            Warnings = warnings,
        };

        // --- 5. Kalıcılık ---
        if (request.Persist)
        {
            response.SavedLayoutIds = await PersistAsync(layoutType, pages, request.ReplaceExisting, ct);
        }

        response.ElapsedMs = sw.ElapsedMilliseconds;
        return response;
    }

    /// <summary>
    /// Üretilen sayfaları <c>scada_layouts</c> tablosuna yazar.
    /// Her sayfa ayrı bir düzen kaydıdır; ilk sayfa varsayılan yapılır.
    /// </summary>
    private async Task<List<string>> PersistAsync(
        string layoutType,
        List<AiPage> pages,
        bool replaceExisting,
        CancellationToken ct)
    {
        // Önceki AI üretimi sayfaları temizle (ad öneki ile işaretlenir).
        if (replaceExisting)
        {
            var existing = await _layouts.GetAllAsync(layoutType, ct);
            foreach (var old in existing.Where(l => l.Name.StartsWith(AiPagePrefix, StringComparison.Ordinal)))
            {
                await _layouts.DeleteAsync(old.Id, ct);
            }
        }

        var ids = new List<string>();

        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];

            var document = new LayoutDocumentDto
            {
                Widgets = page.Widgets.Select(ToWidgetModel).ToList(),
                Canvas = new CanvasSettingsDto(),
            };

            var saved = await _layouts.SaveAsync(new ScadaLayout
            {
                Name = $"{AiPagePrefix}{i + 1} · {page.Name}",
                Type = layoutType,
                // İlk sayfa varsayılan olsun ki runtime doğrudan onu açsın.
                IsDefault = i == 0,
                LayoutJson = JsonSerializer.Serialize(document, AiJsonContext.Default.LayoutDocumentDto),
            }, ct);

            ids.Add(saved.Id);
        }

        _logger.LogInformation(
            "AI düzeni kaydedildi: {Count} sayfa ({Type}).", ids.Count, layoutType);

        return ids;
    }

    /// <summary>AI üretimi sayfaların ad öneki — yeniden üretimde temizlenir.</summary>
    public const string AiPagePrefix = "AI · Page ";

    /// <summary>
    /// <see cref="AiWidget"/> → ön yüz <c>WidgetModel</c> kablo biçimi.
    /// Alan adları frontend types.ts ile birebir eşleşmelidir.
    /// </summary>
    private static WidgetModelDto ToWidgetModel(AiWidget w) => new()
    {
        Id = w.Id,
        Type = w.Type,
        X = w.X,
        Y = w.Y,
        W = w.W,
        H = w.H,
        Z = w.Z,
        Title = w.Title,
        Color = w.Color,
        Binding = new WidgetBindingDto
        {
            TagId = w.TagId,
            TagIds = w.TagIds,
            Min = w.Min,
            Max = w.Max,
            Unit = w.Unit,
            Decimals = w.Decimals,
        },
    };
}
