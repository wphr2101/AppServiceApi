namespace Election.Api;

public sealed record CountyCityRow(string ElectoralDistrict, string ReportingArea, int BallotNumber,
    string CandidateName, long Votes, bool IsElected, string? Party = null, string? Township = null);
public sealed record FinalCandidate(int Number, string Name, long Votes, decimal? VoteShare, bool IsElected, string? Party = null);
public sealed record CountyCityResult(Region Region, string ElectionType, string Status,
    string? SelectedDistrict, string? SelectedReportingArea, string[] Districts, string[] ReportingAreas,
    long? RecordedVotes, IReadOnlyList<FinalCandidate> Candidates,
    string? SelectedTownship = null, string[]? Townships = null);
public sealed class SelectionNotFoundException : Exception;

public static class CountyCityResults
{
    public const string TotalArea = "全選區";
    public static bool IsTownshipType(string type) => type is "township-mayor" or "township-rep";
    public static bool UsesTownship(string type) => IsTownshipType(type) || type == "village-chief";
    public static bool ValidType(string type) => type is "mayor" or "council" || UsesTownship(type);
    public static bool TownshipApplies(Region region) => region.Office == "縣長"
        || region.Code is "65000" or "68000" or "66000" or "64000";

    public static CountyCityResult Build(Region region, string type, IReadOnlyList<CountyCityRow> rows,
        string? district = null, string? area = null, string? township = null)
    {
        if (!ValidType(type)) throw new ArgumentException("Unsupported election type.");
        string[] townships = [];
        if (UsesTownship(type))
        {
            if (IsTownshipType(type) && !TownshipApplies(region))
                return new(region, type, "not-applicable", null, null, [], [], null, [], null, []);
            if (rows.Any(x => string.IsNullOrWhiteSpace(x.Township)))
                throw new InvalidDataException("Township result is missing its township.");
            townships = rows.Select(x => x.Township!).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
            if (townships.Length > 0)
            {
                township ??= townships[0];
                if (!townships.Contains(township)) throw new SelectionNotFoundException();
                // Namespace ballot numbers and electoral districts by the selected township first.
                rows = rows.Where(x => x.Township == township).ToArray();
            }
        }
        else if (township is not null) throw new SelectionNotFoundException();
        if (rows.Any(x => string.IsNullOrWhiteSpace(x.ElectoralDistrict) || string.IsNullOrWhiteSpace(x.ReportingArea)
            || string.IsNullOrWhiteSpace(x.CandidateName) || x.BallotNumber <= 0 || x.Votes < 0))
            throw new InvalidDataException("Invalid final result row.");
        if (rows.GroupBy(x => (x.ElectoralDistrict, x.ReportingArea, x.BallotNumber)).Any(g => g.Count() > 1))
            throw new InvalidDataException("Duplicate candidate/area rows.");
        // Election outcome belongs to the contest, not to the individual reporting area.
        if (rows.GroupBy(x => (x.ElectoralDistrict, x.BallotNumber))
            .Any(g => g.Select(x => (x.CandidateName, x.IsElected, x.Party)).Distinct().Count() != 1))
            throw new InvalidDataException("Candidate identity/outcome differs between reporting areas.");
        foreach (var contest in rows.GroupBy(x => x.ElectoralDistrict))
        {
            var count = contest.Select(x => x.BallotNumber).Distinct().Count();
            if (contest.GroupBy(x => x.ReportingArea).Any(g => g.Count() != count))
                throw new InvalidDataException("Reporting areas have different candidate lists.");
        }
        var districts = rows.Select(x => x.ElectoralDistrict).Distinct()
            .OrderBy(DistrictNumber).ThenBy(x => x, StringComparer.Ordinal).ToArray();
        if (districts.Length == 0)
            return new(region, type, "not-imported", null, null, [], [], null, [], null, townships);
        district ??= districts[0];
        if (!districts.Contains(district)) throw new SelectionNotFoundException();
        var districtRows = rows.Where(x => x.ElectoralDistrict == district).ToArray();
        var areas = districtRows.Select(x => x.ReportingArea).Distinct()
            .OrderBy(x => x != TotalArea).ThenBy(x => x, StringComparer.Ordinal).ToArray();
        area ??= areas[0];
        if (!areas.Contains(area)) throw new SelectionNotFoundException();
        // Select exactly one scope: never sum stored whole-district totals with their breakdowns.
        var selected = districtRows.Where(x => x.ReportingArea == area).ToArray();
        long total;
        try { total = selected.Sum(x => x.Votes); }
        catch (OverflowException error) { throw new InvalidDataException("Vote total overflow.", error); }
        var candidates = selected.OrderByDescending(x => x.Votes).ThenBy(x => x.BallotNumber)
            .Select(x => new FinalCandidate(x.BallotNumber, x.CandidateName, x.Votes,
                total > 0 ? (decimal)x.Votes / total : null, x.IsElected, x.Party)).ToArray();
        return new(region, type, "official", district, area, districts, areas, total, candidates, township, townships);
    }

    private static int DistrictNumber(string label)
    {
        var digits = new string(label.SkipWhile(c => !char.IsAsciiDigit(c)).TakeWhile(char.IsAsciiDigit).ToArray());
        return int.TryParse(digits, out var number) ? number : int.MaxValue;
    }
}

public interface ICountyCityReader
{
    Task<CountyCityResult> ReadAsync(Region region, string type, string? district, string? area,
        CancellationToken cancellationToken, string? township = null);
}
