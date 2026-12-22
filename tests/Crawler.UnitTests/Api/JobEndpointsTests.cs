using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crawler.Domain.Jobs;

namespace Crawler.UnitTests.Api;

public class JobEndpointsTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public JobEndpointsTests() => _client = _factory.CreateClient();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Create_returns_202_with_job_id_location_and_publishes_message()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/jobs") { Content = JsonContent.Create(new { url = "https://example.com" }) };
        request.Headers.Add("X-Correlation-Id", "test-corr-1");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var jobId = body.GetProperty("jobId").GetGuid();
        Assert.EndsWith($"/api/jobs/{jobId}", response.Headers.Location!.ToString());
        Assert.Equal("test-corr-1", response.Headers.GetValues("X-Correlation-Id").Single());

        var published = Assert.Single(_factory.Queue.Published);
        Assert.Equal((jobId, "test-corr-1"), published);
        Assert.Equal(CrawlJob.DefaultMaxDepth, (await _factory.Jobs.GetAsync(jobId, default))!.MaxDepth);
    }

    [Theory]
    [InlineData("""{ "url": "not-a-url" }""", "url")]
    [InlineData("""{ "url": "ftp://example.com" }""", "url")]
    [InlineData("""{ }""", "url")]
    [InlineData("""{ "url": "https://example.com", "maxDepth": 9 }""", "maxDepth")]
    public async Task Create_rejects_invalid_input_with_400_problem(string json, string field)
    {
        var response = await _client.PostAsync("/api/jobs", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
        Assert.Empty(_factory.Queue.Published);
    }

    [Fact]
    public async Task Create_returns_503_and_marks_job_failed_when_broker_is_down()
    {
        _factory.Queue.Fail = true;

        var response = await _client.PostAsJsonAsync("/api/jobs", new { url = "https://example.com" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var job = Assert.Single((await _factory.Jobs.ListAsync(1, 10, default)).Items);
        Assert.Equal(JobStatus.Failed, job.Status);
    }

    [Fact]
    public async Task Get_returns_status_as_string_and_404_for_unknown()
    {
        var created = await CreateJobAsync();

        var body = await _client.GetFromJsonAsync<JsonElement>($"/api/jobs/{created}");
        Assert.Equal("Pending", body.GetProperty("status").GetString());
        Assert.Equal(0, body.GetProperty("progress").GetProperty("percent").GetInt32());

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/jobs/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task History_is_paginated_most_recent_first()
    {
        var first = await CreateJobAsync();
        await Task.Delay(5);
        var second = await CreateJobAsync();

        var page = await _client.GetFromJsonAsync<JsonElement>("/api/jobs?page=1&pageSize=1");

        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(second, page.GetProperty("items")[0].GetProperty("jobId").GetGuid());
        Assert.NotEqual(first, second);
    }

    [Theory]
    [InlineData("/api/jobs?page=0")]
    [InlineData("/api/jobs?pageSize=101")]
    public async Task History_rejects_bad_paging(string url)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Cancel_pending_job_then_cancel_again_is_409()
    {
        var jobId = await CreateJobAsync();

        var first = await _client.PostAsync($"/api/jobs/{jobId}/cancel", null);
        var second = await _client.PostAsync($"/api/jobs/{jobId}/cancel", null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("Canceled", (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Tree_of_job_without_pages_is_empty()
    {
        var jobId = await CreateJobAsync();

        var tree = await _client.GetFromJsonAsync<JsonElement>($"/api/jobs/{jobId}/tree");

        Assert.Equal(0, tree.GetProperty("pageCount").GetInt32());
        Assert.Equal(0, tree.GetProperty("roots").GetArrayLength());
    }

    [Fact]
    public async Task Liveness_probe_does_not_need_dependencies()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health/live")).StatusCode);
    }

    private async Task<Guid> CreateJobAsync()
    {
        var response = await _client.PostAsJsonAsync("/api/jobs", new { url = "https://example.com" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("jobId").GetGuid();
    }
}
