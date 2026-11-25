using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BelfProctor.Services;
using Xunit;

namespace BelfProctor.UnitTests;

public sealed class ClientUpdatePackageTests
{
    [Fact]
    public void SignedCompletePackageExtracts()
    {
        WithPackage(tamper: false, traversal: false, (zip, target, key) =>
        {
            ClientUpdatePackage.VerifyAndExtract(zip, target, "2.0.4", key);
            Assert.True(File.Exists(Path.Combine(target, "BELF.Client.exe")));
        });
    }

    [Fact]
    public void ModifiedPayloadIsRejectedBeforeExtraction()
    {
        WithPackage(tamper: true, traversal: false, (zip, target, key) =>
        {
            Assert.Throws<InvalidDataException>(() => ClientUpdatePackage.VerifyAndExtract(zip, target, "2.0.4", key));
            Assert.False(Directory.Exists(target));
        });
    }

    [Fact]
    public void TraversalEntryIsRejected()
    {
        WithPackage(tamper: false, traversal: true, (zip, target, key) =>
        {
            Assert.Throws<InvalidDataException>(() => ClientUpdatePackage.VerifyAndExtract(zip, target, "2.0.4", key));
            Assert.False(Directory.Exists(target));
        });
    }

    private static void WithPackage(bool tamper, bool traversal, Action<string, string, string> check)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "update-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var zip = Path.Combine(root, "patch.zip");
            var target = Path.Combine(root, "installed");
            var key = Path.Combine(root, ClientUpdatePackage.PublicKeyFile);
            using var rsa = RSA.Create(2048);
            File.WriteAllText(key, rsa.ExportSubjectPublicKeyInfoPem());
            var files = new Dictionary<string, byte[]>
            {
                ["BELF.Client.exe"] = Encoding.UTF8.GetBytes("test executable"),
            };
            if (traversal) files["../outside.txt"] = Encoding.UTF8.GetBytes("bad");
            var manifest = JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = "2.0.4",
                files = files.Select(f => new { path = f.Key, sha256 = Convert.ToHexString(SHA256.HashData(f.Value)).ToLowerInvariant(), size = f.Value.Length }),
            });
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach (var file in files)
                {
                    using var output = archive.CreateEntry(file.Key).Open();
                    output.Write(tamper && file.Key == "BELF.Client.exe" ? Encoding.UTF8.GetBytes("tampered payload") : file.Value);
                }
                using (var output = archive.CreateEntry("manifest.json").Open()) output.Write(manifest);
                var signature = Convert.ToBase64String(rsa.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
                using var signatureOutput = new StreamWriter(archive.CreateEntry("manifest.sig").Open());
                signatureOutput.Write(signature);
            }
            check(zip, target, key);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
