using System.Security.Cryptography;
using NSec.Cryptography;
using Serilog;

namespace Robuster.Engine;

public static class EngineSignatureVerifier
{
    private static readonly ILogger Logger = Log.ForContext(typeof(EngineSignatureVerifier));

    public static bool VerifySignature(Stream dataStream, string hexSignature, string publicKeyPath)
    {
        try
        {
            if (!File.Exists(publicKeyPath))
            {
                Logger.Error("Public key file not found at {Path}", publicKeyPath);
                return false;
            }

            var publicKey = ImportPublicKey(publicKeyPath);
            var sigBytes = Convert.FromHexString(hexSignature);

            dataStream.Position = 0;
            using var ms = new MemoryStream();
            dataStream.CopyTo(ms);

            var verified = SignatureAlgorithm.Ed25519.Verify(publicKey, ms.ToArray(), sigBytes);
            if (!verified)
                Logger.Warning("Signature verification failed for engine build!");

            dataStream.Position = 0;
            return verified;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Exception during engine signature verification");
            return false;
        }
    }

    private static PublicKey ImportPublicKey(string publicKeyPath)
    {
        try
        {
            return PublicKey.Import(SignatureAlgorithm.Ed25519, File.ReadAllBytes(publicKeyPath), KeyBlobFormat.PkixPublicKeyText);
        }
        catch
        {
            var cleanKey = File.ReadAllText(publicKeyPath)
                .Replace("-----BEGIN PUBLIC KEY-----", "")
                .Replace("-----END PUBLIC KEY-----", "")
                .Replace("\r", "")
                .Replace("\n", "")
                .Trim();
            return PublicKey.Import(SignatureAlgorithm.Ed25519, Convert.FromBase64String(cleanKey), KeyBlobFormat.PkixPublicKey);
        }
    }

    public static bool VerifySha256(Stream dataStream, string expectedHexHash)
    {
        dataStream.Position = 0;
        var computedHex = Convert.ToHexString(SHA256.HashData(dataStream));
        dataStream.Position = 0;
        return string.Equals(computedHex, expectedHexHash, StringComparison.OrdinalIgnoreCase);
    }
}
