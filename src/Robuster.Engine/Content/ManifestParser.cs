using System.Text;

namespace Robuster.Engine.Content;

public static class ManifestParser
{
    public const string ExpectedHeader = "Robust Content Manifest 1";

    public static async Task<List<(byte[] Hash, string Path)>> ParseAndValidateAsync(
        Stream rawStream,
        byte[] expectedHashBytes,
        CancellationToken cancellationToken = default)
    {
        using var manifestHasher = Blake2BHasherStream.CreateReader(rawStream, ReadOnlySpan<byte>.Empty, 32);
        using var reader = new StreamReader(manifestHasher, Encoding.UTF8);

        var header = await reader.ReadLineAsync(cancellationToken);
        if (header != ExpectedHeader)
        {
            throw new InvalidDataException($"Unknown manifest header: '{header}'");
        }

        var entries = new List<(byte[] Hash, string Path)>();
        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken)) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var sep = line.IndexOf(' ');
            if (sep <= 0) continue;

            var hex = line[..sep];
            var path = line[(sep + 1)..];
            var hash = Convert.FromHexString(hex);
            entries.Add((hash, path));
        }

        var computedManifestHash = manifestHasher.Finish();
        if (!computedManifestHash.AsSpan().SequenceEqual(expectedHashBytes))
        {
            throw new InvalidDataException(
                $"Manifest hash mismatch! Expected: {Convert.ToHexString(expectedHashBytes)}, computed: {Convert.ToHexString(computedManifestHash)}");
        }

        return entries;
    }
}
