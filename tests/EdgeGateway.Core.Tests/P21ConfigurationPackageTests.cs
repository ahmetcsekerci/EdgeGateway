using System.Security.Cryptography;
using System.Text;
using EdgeGateway.Core.Deployment;
namespace EdgeGateway.Core.Tests;
public sealed class P21ConfigurationPackageTests
{
    [Fact] public void Signed_package_passes_and_target_mismatch_fails_closed() { using var rsa=RSA.Create(); const string json="{}"; var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))); var sig=Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(hash),HashAlgorithmName.SHA256,RSASignaturePadding.Pss)); var p=new ConfigurationPackage("p","1",new("gw","site","1.0",1,2),json,hash,sig,null); var verifier=new RsaConfigurationSignatureVerifier(rsa); Assert.True(ConfigurationPackagePolicy.Preflight(p,verifier,"gw","site",new Version(1,0),1).Accepted); Assert.False(ConfigurationPackagePolicy.Preflight(p,verifier,"other","site",new Version(1,0),1).Accepted); }
}
