using System.Runtime.CompilerServices;

namespace TypeAccessorLib.Tests;

public class AsyncObjectReaderTests
{
    [Fact]
    public async Task ReadsRowsAndDisposesTheAsyncEnumerator()
    {
        bool disposed = false;
        async IAsyncEnumerable<Row> Source()
        {
            try
            {
                await Task.Yield();
                yield return new Row { Name = "Ada" };
                yield return new Row { Name = "Grace" };
            }
            finally
            {
                disposed = true;
            }
        }

        await using (AsyncObjectDataReader<Row> reader = await ObjectReader.CreateAsync(Source()))
        {
            Assert.True(reader.HasRows);
            Assert.Throws<InvalidOperationException>(() => reader.GetValue(0));
            Assert.Throws<NotSupportedException>(() => reader.Read());
            Assert.True(await reader.ReadAsync());
            Assert.Equal("Ada", reader.GetString(0));
            Assert.True(await reader.ReadAsync());
            Assert.Equal("Grace", reader.GetString(0));
            Assert.False(await reader.ReadAsync());
            Assert.True(reader.HasRows);
        }

        Assert.True(disposed);
    }

    [Fact]
    public async Task CancellationIsPassedToTheEnumerator()
    {
        bool disposed = false;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async IAsyncEnumerable<Row> Source([EnumeratorCancellation] CancellationToken token = default)
        {
            try
            {
                yield return new Row();
                started.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                disposed = true;
            }
        }

        await using (AsyncObjectDataReader<Row> reader = await ObjectReader.CreateAsync(Source()))
        using (var cancellation = new CancellationTokenSource())
        {
            Assert.True(await reader.ReadAsync());
            Task<bool> next = reader.ReadAsync(cancellation.Token);
            await started.Task;
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await next);
        }

        Assert.True(disposed);
    }

    [Fact]
    public async Task EmptyReaderAndSynchronousCloseReleaseEnumerator()
    {
        bool disposed = false;
        async IAsyncEnumerable<Row> Source()
        {
            try
            {
                await Task.Yield();
                yield break;
            }
            finally
            {
                disposed = true;
            }
        }

        AsyncObjectDataReader<Row> reader = await ObjectReader.CreateAsync(Source());
        Assert.False(reader.HasRows);
        Assert.False(await reader.ReadAsync());
        reader.Close();
        Assert.True(reader.IsClosed);
        Assert.True(disposed);
    }

    [Fact]
    public async Task FailedPrefetchDisposesTheEnumerator()
    {
        bool disposed = false;
        async IAsyncEnumerable<Row> Source()
        {
            try
            {
                await Task.FromException(new InvalidOperationException("source failed"));
                yield return new Row();
            }
            finally
            {
                disposed = true;
            }
        }

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await ObjectReader.CreateAsync(Source()));
        Assert.Equal("source failed", error.Message);
        Assert.True(disposed);
    }

    public sealed class Row
    {
        public string Name { get; set; } = "";
    }
}
