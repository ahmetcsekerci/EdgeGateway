using EdgeGateway.Host.Tags;

namespace EdgeGateway.Core.Tests;

public sealed class BoundedUploadTests
{
    [Fact]
    public async Task ReadAsync_buffers_non_seekable_upload_and_rewinds_it()
    {
        await using var source = new NonSeekableStream(new byte[] { 1, 2, 3, 4 });
        await using var result = await BoundedUpload.ReadAsync(source, null, 4, CancellationToken.None);

        Assert.True(result.CanSeek);
        Assert.Equal(0, result.Position);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, result.ToArray());
    }

    [Fact]
    public async Task ReadAsync_rejects_declared_or_streamed_content_over_limit()
    {
        await Assert.ThrowsAsync<UploadTooLargeException>(() =>
            BoundedUpload.ReadAsync(Stream.Null, 5, 4, CancellationToken.None));

        await using var source = new NonSeekableStream(new byte[] { 1, 2, 3, 4, 5 });
        await Assert.ThrowsAsync<UploadTooLargeException>(() =>
            BoundedUpload.ReadAsync(source, null, 4, CancellationToken.None));
    }

    [Fact]
    public async Task ReadAsync_respects_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await using var source = new NonSeekableStream(new byte[] { 1 });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BoundedUpload.ReadAsync(source, null, 4, cancellation.Token));
    }

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
        public override long Position { get => base.Position; set => throw new NotSupportedException(); }
    }
}
