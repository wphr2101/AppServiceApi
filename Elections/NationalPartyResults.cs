namespace Election.Api;

public sealed record NationalResultRow(string CountyCity, CountyCityRow Result);
public sealed record NationalPartyTotal(string? Party, long Votes, int ElectedSeats,
    decimal? VoteShare, decimal? SeatShare);
public sealed record NationalPartyResult(string ElectionType, string Status, int ApplicableRegions,
    string[] ImportedRegions, int ContestCount, int OmittedContestCount, int CandidateCount,
    long? RecordedVotes, int? ElectedSeats, IReadOnlyList<NationalPartyTotal> Parties);

public interface INationalPartyReader
{
    Task<NationalPartyResult> ReadNationalAsync(string type, CancellationToken cancellationToken);
}

public static class NationalPartyResults
{
    public static NationalPartyResult Build(string type, IReadOnlyList<NationalResultRow> rows)
    {
        if (!CountyCityResults.ValidType(type)) throw new ArgumentException("Unsupported election type.");
        var applicable = Regions.All.Where(r => !CountyCityResults.IsTownshipType(type)
            || CountyCityResults.TownshipApplies(r)).ToArray();
        foreach (var county in rows.GroupBy(x => x.CountyCity))
        {
            var region = applicable.SingleOrDefault(r => r.Name == county.Key)
                ?? throw new InvalidDataException("Unexpected national result region.");
            foreach (var township in county.GroupBy(x => x.Result.Township))
            {
                if (!CountyCityResults.UsesTownship(type) && township.Key is not null)
                    throw new InvalidDataException("Unexpected township for county/city result.");
                // Reuse the regional identity, duplicate and reporting-area validation for every township.
                CountyCityResults.Build(region, type, township.Select(x => x.Result).ToArray(), township: township.Key);
            }
        }
        var contests = rows.GroupBy(x => (x.CountyCity, x.Result.Township, x.Result.ElectoralDistrict)).ToArray();
        // Only certified whole-contest rows count; never add totals to their reporting-area breakdowns.
        var included = contests.Where(g => g.Any(x => x.Result.ReportingArea == CountyCityResults.TotalArea)).ToArray();
        var selected = included.SelectMany(g => g.Where(x => x.Result.ReportingArea == CountyCityResults.TotalArea)).ToArray();
        if (selected.Length == 0)
            return new(type, "not-imported", applicable.Length, [], 0, contests.Length, 0, null, null, []);
        long votes;
        NationalPartyTotal[] parties;
        var seats = selected.Count(x => x.Result.IsElected);
        try
        {
            votes = selected.Sum(x => x.Result.Votes);
            parties = selected.GroupBy(x => NormalizeParty(x.Result.Party)).Select(g =>
            {
                var partyVotes = g.Sum(x => x.Result.Votes);
                var partySeats = g.Count(x => x.Result.IsElected);
                return new NationalPartyTotal(g.Key, partyVotes, partySeats,
                    votes > 0 ? (decimal)partyVotes / votes : null,
                    seats > 0 ? (decimal)partySeats / seats : null);
            }).OrderByDescending(x => x.Votes).ThenBy(x => x.Party, StringComparer.Ordinal).ToArray();
        }
        catch (OverflowException error) { throw new InvalidDataException("National vote total overflow.", error); }
        var imported = applicable.Where(r => selected.Any(x => x.CountyCity == r.Name)).Select(r => r.Name).ToArray();
        return new(type, "official", applicable.Length, imported, included.Length,
            contests.Length - included.Length, selected.Length, votes, seats, parties);
    }

    private static string? NormalizeParty(string? party) => party?.Trim() switch
    {
        null or "" => null,
        "無" or "無黨籍" or "無黨籍及未經政黨推薦" => "無黨籍",
        var name => name
    };
}
