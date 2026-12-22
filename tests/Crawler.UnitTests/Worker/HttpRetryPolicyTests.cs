using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Crawler.Worker.Fetching;
using Polly;

namespace Crawler.UnitTests.Worker;

public class HttpRetryPolicyTests
{
    private static Outcome<HttpResponseMessage> Response(HttpStatusCode status) => Outcome.FromResult(new HttpResponseMessage(status));

    private static Outcome<HttpResponseMessage> Failure(Exception ex) => Outcome.FromException<HttpResponseMessage>(ex);

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.RequestTimeout, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.OK, false)]
    public void Retries_transient_status_codes_only(HttpStatusCode status, bool retry)
    {
        Assert.Equal(retry, FetchingExtensions.ShouldRetry(Response(status)));
    }

    [Fact]
    public void Retries_network_errors()
    {
        var connectionRefused = new HttpRequestException("Connection refused", new SocketException((int)SocketError.ConnectionRefused));

        Assert.True(FetchingExtensions.ShouldRetry(Failure(connectionRefused)));
    }

    [Fact]
    public void Does_not_retry_tls_certificate_failures()
    {
        var tls = new HttpRequestException(
            "The SSL connection could not be established, see inner exception.",
            new AuthenticationException("The remote certificate is invalid because of errors in the certificate chain: PartialChain"));

        Assert.False(FetchingExtensions.ShouldRetry(Failure(tls)));
    }

    [Fact]
    public void Tls_error_result_is_permanent()
    {
        var result = FetchResult.ForTlsError("PartialChain");

        Assert.False(result.IsSuccess);
        Assert.False(result.IsTransientFailure);
        Assert.Equal("TLS certificate not trusted: PartialChain", result.Error);
    }
}
