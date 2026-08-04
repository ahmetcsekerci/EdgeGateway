using System.Globalization;
using System.Text;

namespace EdgeGateway.Host.Scada;

/// <summary>
/// Hesaplanan etiket formülleri için kendi kendine yeten özyinelemeli-inişli
/// (recursive descent) ifade değerlendirici.
///
/// NEDEN HARİCİ KÜTÜPHANE DEĞİL: NCalc gibi kütüphaneler çalışma zamanında
/// reflection/dynamic kullanır; bu proje Native AOT (<c>PublishAot=true</c>) ile
/// yayınlandığından bu yaklaşım çalışma zamanında kırılır. Buradaki
/// değerlendirici yalnızca statik kod üretir ve AOT ile tam uyumludur.
///
/// Dilbilgisi:
///   expression := term (('+' | '-') term)*
///   term       := factor (('*' | '/' | '%') factor)*
///   factor     := unary ('^' factor)?          // sağ birleşimli
///   unary      := ('+' | '-')? primary
///   primary    := number | tagRef | func '(' args ')' | '(' expression ')'
///   tagRef     := '[' herhangi bir karakter ']'
///
/// Desteklenen fonksiyonlar: abs, sqrt, round, floor, ceil, min, max, avg, pow,
/// clamp, if (koşul, doğruysa, yanlışsa).
/// Karşılaştırma/mantık: &gt; &lt; &gt;= &lt;= == != &amp;&amp; ||  (1 = doğru, 0 = yanlış)
/// </summary>
public static class ExpressionEvaluator
{
    /// <summary>Değerlendirme sonucu.</summary>
    public readonly struct Result
    {
        public bool Success { get; init; }
        public double Value { get; init; }
        public string? Error { get; init; }

        public static Result Ok(double value) => new() { Success = true, Value = value };
        public static Result Fail(string error) => new() { Success = false, Error = error };
    }

    /// <summary>
    /// İfadedeki tüm etiket referanslarını ("[TagId]") çıkarır.
    /// Bağımlılık grafiği ve döngü tespiti için kullanılır.
    /// </summary>
    public static IReadOnlyList<string> ExtractTagReferences(string? expression)
    {
        var refs = new List<string>();
        if (string.IsNullOrWhiteSpace(expression)) return refs;

        var i = 0;
        while (i < expression.Length)
        {
            if (expression[i] == '[')
            {
                var end = expression.IndexOf(']', i + 1);
                if (end < 0) break;

                var tag = expression[(i + 1)..end].Trim();
                if (tag.Length > 0 && !refs.Contains(tag, StringComparer.Ordinal))
                {
                    refs.Add(tag);
                }
                i = end + 1;
            }
            else
            {
                i++;
            }
        }

        return refs;
    }

    /// <summary>
    /// İfadeyi verilen etiket değerleriyle değerlendirir.
    /// Eksik etiket, sıfıra bölme ve sözdizimi hataları istisna yerine
    /// <see cref="Result"/> içinde hata olarak döner.
    /// </summary>
    public static Result Evaluate(string? expression, IReadOnlyDictionary<string, double> tagValues)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return Result.Fail("İfade boş.");
        }

        try
        {
            var parser = new Parser(expression, tagValues);
            var value = parser.ParseExpression();
            parser.SkipWhitespace();

            if (!parser.AtEnd)
            {
                return Result.Fail($"Beklenmeyen karakter: '{parser.Current}' (konum {parser.Position}).");
            }

            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return Result.Fail("Sonuç tanımsız (NaN/Infinity) — sıfıra bölme olabilir.");
            }

            return Result.Ok(value);
        }
        catch (ExpressionException ex)
        {
            return Result.Fail(ex.Message);
        }
        catch (Exception ex)
        {
            return Result.Fail($"Değerlendirme hatası: {ex.Message}");
        }
    }

    /// <summary>
    /// Sözdizimini etiket değeri olmadan doğrular (UI'da anında geri bildirim için).
    /// Bilinmeyen etiketler 1.0 kabul edilir; yalnızca gramer denetlenir.
    /// </summary>
    public static Result Validate(string? expression)
    {
        var refs = ExtractTagReferences(expression);
        var dummy = refs.ToDictionary(r => r, _ => 1.0, StringComparer.Ordinal);
        return Evaluate(expression, dummy);
    }

    private sealed class ExpressionException : Exception
    {
        public ExpressionException(string message) : base(message) { }
    }

    // ------------------------------------------------------------------ parser

    private sealed class Parser
    {
        private readonly string _text;
        private readonly IReadOnlyDictionary<string, double> _values;
        private int _pos;

        public Parser(string text, IReadOnlyDictionary<string, double> values)
        {
            _text = text;
            _values = values;
        }

        public bool AtEnd => _pos >= _text.Length;
        public char Current => _pos < _text.Length ? _text[_pos] : '\0';
        public int Position => _pos;

        public void SkipWhitespace()
        {
            while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos])) _pos++;
        }

        private bool Match(string token)
        {
            SkipWhitespace();
            if (_pos + token.Length > _text.Length) return false;
            if (!_text.AsSpan(_pos, token.Length).SequenceEqual(token)) return false;
            _pos += token.Length;
            return true;
        }

        /// <summary>En düşük öncelik: mantıksal VEYA.</summary>
        public double ParseExpression() => ParseOr();

        private double ParseOr()
        {
            var left = ParseAnd();
            while (true)
            {
                if (Match("||"))
                {
                    var right = ParseAnd();
                    left = (left != 0 || right != 0) ? 1 : 0;
                }
                else return left;
            }
        }

        private double ParseAnd()
        {
            var left = ParseComparison();
            while (true)
            {
                if (Match("&&"))
                {
                    var right = ParseComparison();
                    left = (left != 0 && right != 0) ? 1 : 0;
                }
                else return left;
            }
        }

        private double ParseComparison()
        {
            var left = ParseAdditive();
            while (true)
            {
                // Çok karakterli operatörler önce denenmelidir (>= , <= , == , !=).
                if (Match(">=")) left = left >= ParseAdditive() ? 1 : 0;
                else if (Match("<=")) left = left <= ParseAdditive() ? 1 : 0;
                else if (Match("==")) left = Math.Abs(left - ParseAdditive()) < 1e-9 ? 1 : 0;
                else if (Match("!=")) left = Math.Abs(left - ParseAdditive()) >= 1e-9 ? 1 : 0;
                else if (Match(">")) left = left > ParseAdditive() ? 1 : 0;
                else if (Match("<")) left = left < ParseAdditive() ? 1 : 0;
                else return left;
            }
        }

        private double ParseAdditive()
        {
            var left = ParseTerm();
            while (true)
            {
                SkipWhitespace();
                if (Current == '+') { _pos++; left += ParseTerm(); }
                else if (Current == '-') { _pos++; left -= ParseTerm(); }
                else return left;
            }
        }

        private double ParseTerm()
        {
            var left = ParseFactor();
            while (true)
            {
                SkipWhitespace();
                if (Current == '*') { _pos++; left *= ParseFactor(); }
                else if (Current == '/')
                {
                    _pos++;
                    var divisor = ParseFactor();
                    if (Math.Abs(divisor) < double.Epsilon)
                    {
                        throw new ExpressionException("Sıfıra bölme.");
                    }
                    left /= divisor;
                }
                else if (Current == '%')
                {
                    _pos++;
                    var divisor = ParseFactor();
                    if (Math.Abs(divisor) < double.Epsilon)
                    {
                        throw new ExpressionException("Sıfıra bölme (mod).");
                    }
                    left %= divisor;
                }
                else return left;
            }
        }

        /// <summary>Üs alma — sağ birleşimli (2^3^2 = 2^(3^2)).</summary>
        private double ParseFactor()
        {
            var baseValue = ParseUnary();
            SkipWhitespace();
            if (Current == '^')
            {
                _pos++;
                return Math.Pow(baseValue, ParseFactor());
            }
            return baseValue;
        }

        private double ParseUnary()
        {
            SkipWhitespace();
            if (Current == '-') { _pos++; return -ParseUnary(); }
            if (Current == '+') { _pos++; return ParseUnary(); }
            if (Current == '!') { _pos++; return ParseUnary() == 0 ? 1 : 0; }
            return ParsePrimary();
        }

        private double ParsePrimary()
        {
            SkipWhitespace();

            if (AtEnd)
            {
                throw new ExpressionException("İfade beklenmedik şekilde bitti.");
            }

            // Parantezli alt ifade
            if (Current == '(')
            {
                _pos++;
                var value = ParseExpression();
                SkipWhitespace();
                if (Current != ')')
                {
                    throw new ExpressionException($"Kapanış parantezi eksik (konum {_pos}).");
                }
                _pos++;
                return value;
            }

            // Etiket referansı: [ns=3;s=FastUInt1]
            if (Current == '[')
            {
                var end = _text.IndexOf(']', _pos + 1);
                if (end < 0)
                {
                    throw new ExpressionException("Etiket referansı kapatılmamış (']' eksik).");
                }

                var tagId = _text[(_pos + 1)..end].Trim();
                _pos = end + 1;

                if (tagId.Length == 0)
                {
                    throw new ExpressionException("Boş etiket referansı '[]'.");
                }

                if (!_values.TryGetValue(tagId, out var value))
                {
                    throw new ExpressionException($"Etiket için değer yok: '{tagId}'.");
                }

                return value;
            }

            // Sayı
            if (char.IsDigit(Current) || Current == '.')
            {
                var start = _pos;
                while (!AtEnd && (char.IsDigit(Current) || Current == '.')) _pos++;

                // Bilimsel gösterim: 1.5e-3
                if (!AtEnd && (Current == 'e' || Current == 'E'))
                {
                    var save = _pos;
                    _pos++;
                    if (!AtEnd && (Current == '+' || Current == '-')) _pos++;
                    if (!AtEnd && char.IsDigit(Current))
                    {
                        while (!AtEnd && char.IsDigit(Current)) _pos++;
                    }
                    else
                    {
                        _pos = save; // 'e' sayının parçası değilmiş
                    }
                }

                var text = _text[start.._pos];
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                {
                    throw new ExpressionException($"Geçersiz sayı: '{text}'.");
                }
                return number;
            }

            // Fonksiyon veya sabit
            if (char.IsLetter(Current) || Current == '_')
            {
                var start = _pos;
                while (!AtEnd && (char.IsLetterOrDigit(Current) || Current == '_')) _pos++;
                var name = _text[start.._pos].ToLowerInvariant();

                SkipWhitespace();

                // Sabitler
                if (Current != '(')
                {
                    return name switch
                    {
                        "pi" => Math.PI,
                        "e" => Math.E,
                        "true" => 1,
                        "false" => 0,
                        _ => throw new ExpressionException($"Bilinmeyen tanımlayıcı: '{name}'.")
                    };
                }

                // Fonksiyon çağrısı
                _pos++; // '('
                var args = new List<double>();
                SkipWhitespace();
                if (Current != ')')
                {
                    do
                    {
                        args.Add(ParseExpression());
                        SkipWhitespace();
                    } while (Match(","));
                }

                SkipWhitespace();
                if (Current != ')')
                {
                    throw new ExpressionException($"'{name}' fonksiyonunda kapanış parantezi eksik.");
                }
                _pos++;

                return ApplyFunction(name, args);
            }

            throw new ExpressionException($"Beklenmeyen karakter: '{Current}' (konum {_pos}).");
        }

        private static double ApplyFunction(string name, List<double> a)
        {
            void Require(int count)
            {
                if (a.Count != count)
                {
                    throw new ExpressionException($"'{name}' fonksiyonu {count} argüman bekler, {a.Count} verildi.");
                }
            }

            switch (name)
            {
                case "abs": Require(1); return Math.Abs(a[0]);
                case "sqrt":
                    Require(1);
                    if (a[0] < 0) throw new ExpressionException("sqrt: negatif sayının karekökü alınamaz.");
                    return Math.Sqrt(a[0]);
                case "floor": Require(1); return Math.Floor(a[0]);
                case "ceil": Require(1); return Math.Ceiling(a[0]);
                case "round":
                    if (a.Count == 1) return Math.Round(a[0], MidpointRounding.AwayFromZero);
                    if (a.Count == 2) return Math.Round(a[0], (int)Math.Clamp(a[1], 0, 15), MidpointRounding.AwayFromZero);
                    throw new ExpressionException("round: 1 veya 2 argüman bekler.");
                case "pow": Require(2); return Math.Pow(a[0], a[1]);
                case "log":
                    if (a.Count == 1) return a[0] > 0 ? Math.Log(a[0]) : throw new ExpressionException("log: pozitif sayı bekler.");
                    if (a.Count == 2) return Math.Log(a[0], a[1]);
                    throw new ExpressionException("log: 1 veya 2 argüman bekler.");
                case "min":
                    if (a.Count == 0) throw new ExpressionException("min: en az 1 argüman bekler.");
                    return a.Min();
                case "max":
                    if (a.Count == 0) throw new ExpressionException("max: en az 1 argüman bekler.");
                    return a.Max();
                case "avg":
                    if (a.Count == 0) throw new ExpressionException("avg: en az 1 argüman bekler.");
                    return a.Average();
                case "sum": return a.Sum();
                case "clamp": Require(3); return Math.Clamp(a[0], a[1], a[2]);
                case "if": Require(3); return a[0] != 0 ? a[1] : a[2];
                default:
                    throw new ExpressionException($"Bilinmeyen fonksiyon: '{name}'.");
            }
        }
    }

    /// <summary>Hata mesajlarını UI'da göstermek için kısa yardımcı.</summary>
    public static string Describe(Result result) =>
        result.Success
            ? result.Value.ToString("G6", CultureInfo.InvariantCulture)
            : result.Error ?? "bilinmeyen hata";

    /// <summary>Desteklenen fonksiyon adları (UI ipucu için).</summary>
    public static readonly string[] SupportedFunctions =
    [
        "abs", "sqrt", "floor", "ceil", "round", "pow", "log",
        "min", "max", "avg", "sum", "clamp", "if"
    ];

    /// <summary>İfade örneği üretir (UI yer tutucusu).</summary>
    public static string BuildSample(string tagA, string tagB) =>
        new StringBuilder()
            .Append('[').Append(tagA).Append("] * 2.5 / 10 + [").Append(tagB).Append(']')
            .ToString();
}
