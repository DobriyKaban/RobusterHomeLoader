namespace Robuster.Engine;

internal static class StreamProgressExtensions
{
    public static async Task CopyToWithProgressAsync(
        this Stream source, Stream destination, long totalBytes, IProgress<float>? progress, CancellationToken cancellationToken)
    {
        if (totalBytes <= 0 || progress == null)
        {
            await source.CopyToAsync(destination, cancellationToken);
            return;
        }

        var buffer = new byte[81920];
        long totalRead = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            totalRead += read;
            progress.Report((float)totalRead / totalBytes);
        }
    }
}
