using Microsoft.Data.SqlClient;

namespace Election.Api;

public static class ElectionEndpoints
{
    public static IServiceCollection AddElectionResults(this IServiceCollection services)
    {
        services.AddScoped<ICountyCityReader, SqlElectionReader>();
        services.AddScoped<INationalPartyReader, SqlElectionReader>();
        return services;
    }

    public static IEndpointRouteBuilder MapElectionResults(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/elections/2026").AllowAnonymous();
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.XContentTypeOptions = "nosniff";
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });
        group.MapGet("", () => Microsoft.AspNetCore.Http.Results.Ok(new
        {
            year = 2026, name = "115年地方公職人員選舉", date = "2026-11-28",
            scope = "縣市長、縣市議員、鄉鎮市區長、鄉鎮市區民代表、村里長",
            sourceUrl = Regions.SourceUrl, readOnly = true,
            electionTypes = new[] { new { code = "mayor", name = "縣市長" }, new { code = "council", name = "縣市議員" },
                new { code = "township-mayor", name = "鄉鎮市區長" }, new { code = "township-rep", name = "鄉鎮市區民代表" },
                new { code = "village-chief", name = "村里長" } }
        }));
        group.MapGet("/regions", () => Microsoft.AspNetCore.Http.Results.Ok(Regions.All));
        group.MapGet("/national/parties", async (
            string? type, INationalPartyReader reader, ILoggerFactory loggerFactory, CancellationToken cancellationToken) =>
        {
            type ??= "mayor";
            if (!CountyCityResults.ValidType(type)) return Microsoft.AspNetCore.Http.Results.BadRequest(new { code = "INVALID_SELECTION" });
            try { return Microsoft.AspNetCore.Http.Results.Ok(await reader.ReadNationalAsync(type, cancellationToken)); }
            catch (DatabaseNotConfiguredException) { return Unavailable(true); }
            catch (Exception error) when (error is SqlException or InvalidDataException)
            {
                loggerFactory.CreateLogger("ElectionResults").LogError(error, "Failed to read national party totals for {ElectionType}", type);
                return Unavailable(false);
            }
        });
        group.MapGet("/regions/{code}/results", async (
            string code, string? type, string? district, string? area, string? township,
            ICountyCityReader reader, ILoggerFactory loggerFactory, CancellationToken cancellationToken) =>
        {
            var region = Regions.Find(code);
            if (region is null) return Microsoft.AspNetCore.Http.Results.NotFound();
            type ??= "mayor";
            if (!CountyCityResults.ValidType(type) || district is { Length: > 100 } || area is { Length: > 100 } || township is { Length: > 100 }
                || township is not null && (!CountyCityResults.UsesTownship(type) || string.IsNullOrWhiteSpace(township))
                || district is not null && string.IsNullOrWhiteSpace(district)
                || area is not null && string.IsNullOrWhiteSpace(area))
                return Microsoft.AspNetCore.Http.Results.BadRequest(new { code = "INVALID_SELECTION" });
            try { return Microsoft.AspNetCore.Http.Results.Ok(await reader.ReadAsync(region, type, district, area, cancellationToken, township)); }
            catch (SelectionNotFoundException) { return Microsoft.AspNetCore.Http.Results.NotFound(); }
            catch (DatabaseNotConfiguredException) { return Unavailable(true); }
            catch (Exception error) when (error is SqlException or InvalidDataException)
            {
                loggerFactory.CreateLogger("ElectionResults").LogError(error, "Failed to read election results for {RegionCode}", code);
                return Unavailable(false);
            }
        });
        group.MapMethods("/{**path}", ["POST", "PUT", "PATCH", "DELETE"],
            (HttpContext context) =>
            {
                context.Response.Headers.Allow = "GET";
                return Microsoft.AspNetCore.Http.Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
            });
        return endpoints;
    }

    private static IResult Unavailable(bool notConfigured) => Microsoft.AspNetCore.Http.Results.Problem(
        statusCode: 503, title: notConfigured ? "Election database is not configured." : "Election results are temporarily unavailable.",
        extensions: new Dictionary<string, object?> { ["code"] = notConfigured ? "DATABASE_NOT_CONFIGURED" : "RESULTS_UNAVAILABLE" });
}
