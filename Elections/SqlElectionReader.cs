using System.Data;
using Microsoft.Data.SqlClient;

namespace Election.Api;

public sealed class DatabaseNotConfiguredException : Exception;

public sealed class SqlElectionReader(IConfiguration configuration) : ICountyCityReader, INationalPartyReader
{
    public async Task<CountyCityResult> ReadAsync(Region region, string type, string? district, string? area,
        CancellationToken cancellationToken, string? township = null)
    {
        var isTownship = CountyCityResults.IsTownshipType(type);
        if (isTownship && !CountyCityResults.TownshipApplies(region))
            return CountyCityResults.Build(region, type, [], district, area, township);
        var rows = await LoadRowsAsync(type, region.Name, cancellationToken);
        return CountyCityResults.Build(region, type, rows.Select(x => x.Result).ToArray(), district, area, township);
    }

    public async Task<NationalPartyResult> ReadNationalAsync(string type, CancellationToken cancellationToken)
        => NationalPartyResults.Build(type, await LoadRowsAsync(type, null, cancellationToken));

    private async Task<IReadOnlyList<NationalResultRow>> LoadRowsAsync(string type, string? countyCity,
        CancellationToken cancellationToken)
    {
        var isTownship = CountyCityResults.IsTownshipType(type);
        var isVillage = type == "village-chief";
        var usesTownship = CountyCityResults.UsesTownship(type);
        var connectionString = configuration.GetConnectionString("ElectionReadOnly");
        if (string.IsNullOrWhiteSpace(connectionString)) throw new DatabaseNotConfiguredException();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        var table = isVillage ? "election.VillageResults"
            : isTownship ? "election.TownshipResults" : "election.CountyCityResults";
        // Detect the new table without running DDL; the owner applies schema changes manually.
        await using var schemaCommand = connection.CreateCommand();
        schemaCommand.CommandTimeout = 10;
        schemaCommand.CommandText = $"SELECT COL_LENGTH(N'{table}', N'Party');";
        var partyColumn = await schemaCommand.ExecuteScalarAsync(cancellationToken);
        if (usesTownship && partyColumn is null or DBNull)
            return [];
        var partyProjection = partyColumn is not null and not DBNull ? "Party" : "CAST(NULL AS nvarchar(100)) AS Party";
        var townshipProjection = usesTownship ? "Township" : "CAST(NULL AS nvarchar(100)) AS Township";
        var districtProjection = isVillage ? "Village AS ElectoralDistrict" : "ElectoralDistrict";
        var areaProjection = isVillage ? "N'全選區' AS ReportingArea" : "ReportingArea";
        var typePredicate = isVillage ? "" : " AND ElectionType = @electionType";
        var countyPredicate = countyCity is null ? "" : " AND CountyCity = @countyCity";
        // One SELECT reads final results and filter options consistently. All input is parameterized.
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 10;
        command.CommandText = $"""
            SELECT {districtProjection}, {areaProjection}, BallotNumber, CandidateName, Votes, IsElected, {partyProjection}, {townshipProjection}, CountyCity
            FROM {table}
            WHERE 1 = 1{countyPredicate}{typePredicate}
            ORDER BY CountyCity, ElectoralDistrict, ReportingArea, BallotNumber;
            """;
        if (countyCity is not null) command.Parameters.Add("@countyCity", SqlDbType.NVarChar, 20).Value = countyCity;
        command.Parameters.Add("@electionType", SqlDbType.VarChar, 16).Value = type;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<NationalResultRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new(reader.GetString(8), new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2),
                reader.GetString(3), reader.GetInt64(4), reader.GetBoolean(5), reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7))));
        }
        return rows;
    }
}
