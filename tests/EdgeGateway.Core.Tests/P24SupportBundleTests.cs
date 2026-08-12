using System.IO.Compression; using EdgeGateway.Core.Diagnostics;
namespace EdgeGateway.Core.Tests;
public sealed class P24SupportBundleTests
{
    [Fact] public async Task Bundle_redacts_configuration_and_sensitive_logs() { var dir=Directory.CreateTempSubdirectory(); try { var path=Path.Combine(dir.FullName,"support.zip"); await SupportBundleGenerator.CreateAsync(path,new("1","abc",DateTimeOffset.UtcNow,1),new Dictionary<string,string?>{{"Jwt:Secret","unsafe"}},["token=unsafe"]); using var zip=ZipFile.OpenRead(path); using var reader=new StreamReader(zip.GetEntry("configuration-summary.json")!.Open()); Assert.DoesNotContain("unsafe",await reader.ReadToEndAsync()); using var logs=new StreamReader(zip.GetEntry("logs/sanitized.log")!.Open()); Assert.DoesNotContain("unsafe",await logs.ReadToEndAsync()); } finally { dir.Delete(true); } }
}
