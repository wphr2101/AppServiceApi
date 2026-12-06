using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Election.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CustomerOperations.Api.Tests;

public sealed class ElectionRoutesTests
{
    private static WebApplicationFactory<Program> Factory(bool withRows = false)
        => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("environment", "Production");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:ElectionReadOnly"] = "",
                ["ConnectionStrings:DefaultConnection"] = "not-an-election-connection"
            }));
            if (withRows) builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ICountyCityReader, FixtureReader>();
                services.AddSingleton<INationalPartyReader, FixtureReader>();
            });
        });

    [Fact]
    public async Task Public_election_catalog_is_anonymous_without_disabling_portfolio_authorization()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        var regions = await client.GetFromJsonAsync<Region[]>("/api/elections/2026/regions");
        Assert.Equal(22, regions!.Length);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/orders")).StatusCode);
        var metadata = await client.GetFromJsonAsync<JsonElement>("/api/elections/2026");
        Assert.True(metadata.GetProperty("readOnly").GetBoolean());
    }

    [Theory]
    [InlineData("/api/elections/2026/regions/65000/results")]
    [InlineData("/api/elections/2026/national/parties")]
    public async Task Missing_dedicated_connection_is_503_and_never_uses_default_logistics_connection(string path)
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("DATABASE_NOT_CONFIGURED", body.GetProperty("code").GetString());
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
    }

    [Theory]
    [InlineData("mayor")]
    [InlineData("council")]
    [InlineData("township-mayor")]
    [InlineData("township-rep")]
    [InlineData("village-chief")]
    public async Task Both_readonly_routes_work_anonymously_in_production_for_every_type(string type)
    {
        await using var factory = Factory(true);
        using var client = factory.CreateClient();
        var regional = await client.GetFromJsonAsync<JsonElement>($"/api/elections/2026/regions/65000/results?type={type}");
        Assert.Equal("official", regional.GetProperty("status").GetString());
        Assert.Equal(80, regional.GetProperty("recordedVotes").GetInt64());
        var national = await client.GetFromJsonAsync<JsonElement>($"/api/elections/2026/national/parties?type={type}");
        Assert.Equal(80, national.GetProperty("recordedVotes").GetInt64());
        Assert.Equal(1, national.GetProperty("electedSeats").GetInt32());
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Mutations_are_405_even_with_portfolio_spa_and_api_fallback_routes(string method)
    {
        await using var factory = Factory(true);
        using var client = factory.CreateClient();
        foreach (var path in new[] { "/api/elections/2026", "/api/elections/2026/regions",
            "/api/elections/2026/regions/65000/results", "/api/elections/2026/national/parties" })
        {
            var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        }
    }

    private sealed class FixtureReader : ICountyCityReader, INationalPartyReader
    {
        private static CountyCityRow[] Rows(string type) => [new("Test district", "全選區", 1, "Test candidate", 80, true, "無",
            CountyCityResults.UsesTownship(type) ? "Test township" : null)];
        public Task<CountyCityResult> ReadAsync(Region region, string type, string? district, string? area,
            CancellationToken cancellationToken, string? township = null)
            => Task.FromResult(CountyCityResults.Build(region, type, Rows(type), district, area, township));
        public Task<NationalPartyResult> ReadNationalAsync(string type, CancellationToken cancellationToken)
            => Task.FromResult(NationalPartyResults.Build(type, Rows(type).Select(r => new NationalResultRow("新北市", r)).ToArray()));
    }
}
