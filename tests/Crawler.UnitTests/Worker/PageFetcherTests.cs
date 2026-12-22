using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Crawler.Worker;
using Crawler.Worker.Fetching;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Crawler.UnitTests.Worker;

public class PageFetcherTests
{
    [Fact]
    public async Task A_body_that_stalls_after_the_headers_times_out()
    {
        // Headers arrive at once, then the body never finishes: only the fetcher's own deadline can stop it.
        var options = new CrawlOptions { RequestTimeoutSeconds = 1, HttpRetryCount = 0 };
        using var http = new HttpClient(new StallingBodyHandler()) { Timeout = Timeout.InfiniteTimeSpan };
        var fetcher = new PageFetcher(http, Options.Create(options), NullLogger<PageFetcher>.Instance);

        var stopwatch = Stopwatch.StartNew();
        var result = await fetcher.FetchAsync(new Uri("http://slow.test/"), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.True(result.IsTransientFailure);
        Assert.Equal("Timed out", result.Error);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30));
    }

    private sealed class StallingBodyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var content = new StreamContent(new StallingStream());
            content.Headers.ContentType = new MediaTypeHeaderValue("text/html");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content, RequestMessage = request });
        }
    }

    /// <summary>Returns a few bytes, then blocks until cancelled.</summary>
    private sealed class StallingStream : Stream
    {
        private bool _sentFirstChunk;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (!_sentFirstChunk)
            {
                _sentFirstChunk = true;
                "<html>"u8.CopyTo(buffer.Span);
                return 6;
            }

            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
