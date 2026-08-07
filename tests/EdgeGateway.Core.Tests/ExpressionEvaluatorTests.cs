using EdgeGateway.Host.Scada;
using Xunit;

namespace EdgeGateway.Core.Tests;

/// <summary>
/// Hesaplanan etiket (calculated tag) aritmetik değerlendiricisi için testler.
/// AOT-uyumlu <see cref="ExpressionEvaluator"/> özyinelemeli-inişli ayrıştırıcısının
/// operatör önceliği, fonksiyonlar, etiket referansları ve hata yollarını doğrular.
/// </summary>
public sealed class ExpressionEvaluatorTests
{
    private static readonly Dictionary<string, double> Tags = new(StringComparer.Ordinal)
    {
        ["A"] = 10.0,
        ["B"] = 4.0,
        ["Boiler.Temp"] = 76.7,
        ["ns=3;s=FastUInt1"] = 3.0,
    };

    private static double Eval(string expr)
    {
        var result = ExpressionEvaluator.Evaluate(expr, Tags);
        Assert.True(result.Success, $"Değerlendirme başarısız: {result.Error}");
        return result.Value;
    }

    // ---- Temel aritmetik ------------------------------------------------

    [Theory]
    [InlineData("2 + 3", 5)]
    [InlineData("10 - 4", 6)]
    [InlineData("6 * 7", 42)]
    [InlineData("20 / 4", 5)]
    [InlineData("17 % 5", 2)]
    [InlineData("2 ^ 10", 1024)]
    public void Arithmetic_BasicOperators(string expr, double expected)
    {
        Assert.Equal(expected, Eval(expr), 9);
    }

    [Theory]
    [InlineData("2 + 3 * 4", 14)]        // çarpma önce
    [InlineData("(2 + 3) * 4", 20)]      // parantez önceliği
    [InlineData("2 + 3 * 4 - 6 / 2", 11)]
    [InlineData("-5 + 3", -2)]           // tekli eksi
    [InlineData("2 ^ 3 ^ 2", 512)]       // sağ birleşimli (2^(3^2))
    public void Arithmetic_OperatorPrecedence(string expr, double expected)
    {
        Assert.Equal(expected, Eval(expr), 9);
    }

    // ---- Etiket referansları --------------------------------------------

    [Theory]
    [InlineData("[A] + [B]", 14)]
    [InlineData("[A] * [B]", 40)]
    [InlineData("[A] / [B]", 2.5)]
    [InlineData("[Boiler.Temp] * 1.8 + 32", 170.06)] // °C → °F
    [InlineData("[ns=3;s=FastUInt1] + 1", 4)]        // OPC UA NodeId biçimli etiket
    public void TagReferences_ResolveAndCompute(string expr, double expected)
    {
        Assert.Equal(expected, Eval(expr), 6);
    }

    // ---- Fonksiyonlar ---------------------------------------------------

    [Theory]
    [InlineData("abs(-9)", 9)]
    [InlineData("sqrt(144)", 12)]
    [InlineData("min(3, 7, 2)", 2)]
    [InlineData("max(3, 7, 2)", 7)]
    [InlineData("avg(2, 4, 6)", 4)]
    [InlineData("round(3.14159, 2)", 3.14)]
    [InlineData("clamp(150, 0, 100)", 100)]
    [InlineData("if([A] > [B], 1, 0)", 1)]
    [InlineData("floor(9.9)", 9)]
    [InlineData("ceil(9.1)", 10)]
    public void Functions_EvaluateCorrectly(string expr, double expected)
    {
        Assert.Equal(expected, Eval(expr), 9);
    }

    // ---- Karşılaştırma / mantık -----------------------------------------

    [Theory]
    [InlineData("[A] > [B]", 1)]
    [InlineData("[A] < [B]", 0)]
    [InlineData("[A] >= 10", 1)]
    [InlineData("[B] == 4", 1)]
    [InlineData("[A] != [B]", 1)]
    [InlineData("([A] > 5) && ([B] < 5)", 1)]
    [InlineData("([A] > 50) || ([B] < 5)", 1)]
    public void Comparison_ReturnsBooleanAsOneOrZero(string expr, double expected)
    {
        Assert.Equal(expected, Eval(expr), 9);
    }

    // ---- Hata yolları ---------------------------------------------------

    [Fact]
    public void DivisionByZero_FailsGracefully()
    {
        var result = ExpressionEvaluator.Evaluate("[A] / 0", Tags);
        Assert.False(result.Success);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void MissingTag_FailsWithError()
    {
        var result = ExpressionEvaluator.Evaluate("[DoesNotExist] + 1", Tags);
        Assert.False(result.Success);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void SyntaxError_FailsWithoutThrowing()
    {
        var result = ExpressionEvaluator.Evaluate("2 + + *", Tags);
        Assert.False(result.Success);
    }

    [Fact]
    public void EmptyExpression_Fails()
    {
        var result = ExpressionEvaluator.Evaluate("", Tags);
        Assert.False(result.Success);
    }

    // ---- Sözdizimi doğrulama (değer olmadan) ----------------------------

    [Fact]
    public void Validate_AcceptsWellFormedExpression()
    {
        var result = ExpressionEvaluator.Validate("[X] * 2 + [Y]");
        Assert.True(result.Success);
    }

    [Fact]
    public void Validate_RejectsUnbalancedParentheses()
    {
        var result = ExpressionEvaluator.Validate("(2 + 3");
        Assert.False(result.Success);
    }

    [Fact]
    public void ExtractTagReferences_FindsAllUniqueTags()
    {
        var refs = ExpressionEvaluator.ExtractTagReferences("[A] + [B] * [A] - [Boiler.Temp]");
        Assert.Equal(new[] { "A", "B", "Boiler.Temp" }, refs);
    }
}
