namespace RfiInspector.Analysis;

/// <summary>
/// Display-only 50/60 Hz harmonic family hints. Never collapses distinct offset sources.
/// </summary>
public static class HarmonicFamilyGrouper
{
    private const double ResidualToleranceHz = 8.0;

    /// <summary>
    /// Groups source keys that share a common residual on a 50 or 60 Hz lattice.
    /// Returns empty map when fewer than 3 members would share a family (too weak to show).
    /// </summary>
    public static IReadOnlyDictionary<int, HarmonicFamilyInfo> AssignFamilies(
        IReadOnlyList<int> sourceKeys)
    {
        ArgumentNullException.ThrowIfNull(sourceKeys);
        if (sourceKeys.Count < 3)
        {
            return new Dictionary<int, HarmonicFamilyInfo>();
        }

        var unique = sourceKeys.Where(k => k > 0).Distinct().OrderBy(k => k).ToList();
        if (unique.Count < 3)
        {
            return new Dictionary<int, HarmonicFamilyInfo>();
        }

        // Prefer the denser lattice (50 vs 60) without merging unrelated residuals.
        var best60 = BuildFamilies(unique, fundamentalHz: 60);
        var best50 = BuildFamilies(unique, fundamentalHz: 50);

        int score60 = best60.Values.Sum(f => f.MemberCount);
        int score50 = best50.Values.Sum(f => f.MemberCount);
        var chosen = score50 > score60 ? best50 : best60;

        // Drop tiny families — a single harmonic is not a useful display group.
        return chosen
            .Where(kv => kv.Value.MemberCount >= 3)
            .ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    private static Dictionary<int, HarmonicFamilyInfo> BuildFamilies(
        IReadOnlyList<int> keys,
        int fundamentalHz)
    {
        // residual_bin → members
        var buckets = new Dictionary<int, List<int>>();
        foreach (int key in keys)
        {
            double residual = PositiveMod(key, fundamentalHz);
            int residualBin = (int)Math.Round(residual / ResidualToleranceHz) * (int)ResidualToleranceHz;
            // Fold near-fundamental residuals into 0 (exact harmonics).
            if (Math.Abs(residual - fundamentalHz) <= ResidualToleranceHz
                || residual <= ResidualToleranceHz)
            {
                residualBin = 0;
            }

            if (!buckets.TryGetValue(residualBin, out var list))
            {
                list = new List<int>();
                buckets[residualBin] = list;
            }

            list.Add(key);
        }

        var result = new Dictionary<int, HarmonicFamilyInfo>();
        int familySerial = 1;
        foreach (var (residualBin, members) in buckets.OrderBy(b => b.Key))
        {
            if (members.Count < 3)
            {
                continue;
            }

            int familyId = (fundamentalHz * 1000) + residualBin + familySerial;
            familySerial++;
            string hint = residualBin == 0
                ? $"{fundamentalHz} Hz harmonic family · {members.Count} sources"
                : $"{fundamentalHz} Hz family (resid {residualBin} Hz) · {members.Count} sources";

            var info = new HarmonicFamilyInfo(familyId, fundamentalHz, residualBin, members.Count, hint);
            foreach (int key in members)
            {
                result[key] = info;
            }
        }

        return result;
    }

    private static double PositiveMod(double value, double modulus)
    {
        double r = value % modulus;
        return r < 0 ? r + modulus : r;
    }
}

/// <summary>Display-only harmonic family metadata for a durable source.</summary>
public readonly record struct HarmonicFamilyInfo(
    int FamilyId,
    int FundamentalHz,
    int ResidualBinHz,
    int MemberCount,
    string Hint);
