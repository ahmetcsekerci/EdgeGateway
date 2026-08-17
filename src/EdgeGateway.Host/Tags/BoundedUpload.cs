namespace EdgeGateway.Host.Tags;

/// <summary>
/// Converts an asynchronous ASP.NET upload stream into a bounded, seekable
/// buffer before a synchronous file-format library is invoked.
/// </summary>
public static class BoundedUpload
{
    public static async Task<MemoryStream> ReadAsync(
        Stream source,
        long? declaredLength,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        if (declaredLength is < 0)
            throw new InvalidDataException("Upload length is invalid.");
        if (declaredLength > maxBytes)
            throw new UploadTooLargeException(maxBytes);

        var initialCapacity = declaredLength is > 0 and <= int.MaxValue
            ? (int)declaredLength.Value
            : 0;
        var destination = new MemoryStream(initialCapacity);
        var buffer = new byte[64 * 1024];
        long total = 0;

        try
        {
            while (true)
            {
                var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                total += read;
                if (total > maxBytes)
                    throw new UploadTooLargeException(maxBytes);
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            destination.Position = 0;
            return destination;
        }
        catch
        {
            await destination.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}

public sealed class UploadTooLargeException(long maxBytes)
    : IOException($"Maximum file size is {maxBytes} bytes");
