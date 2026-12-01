using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public sealed class HarmonicFamilyGrouperTests
{
    [Fact]
    public void AssignFamilies_RequiresAtLeastThreeMembers()
    {
        var map = HarmonicFamilyGrouper.AssignFamilies([60, 120]);
        Assert.Empty(map);
    }

    [Fact]
    public void AssignFamilies_GroupsSixtyHzComb()
    {
        var keys = new[] { 60, 120, 180, 240, 300, 360 };
        var map = HarmonicFamilyGrouper.AssignFamilies(keys);
        Assert.Equal(keys.Length, map.Count);
        Assert.True(map.Values.All(f => f.FundamentalHz is 50 or 60));
        Assert.True(map.Values.All(f => f.MemberCount >= 3));
    }

    [Fact]
    public void AssignFamilies_DoesNotMergeDistinctResidualsIntoOneSource()
    {
        // Two parallel combs: exact harmonics and +15 Hz residual teeth.
        var keys = new[] { 60, 120, 180, 240, 75, 135, 195, 255 };
        var map = HarmonicFamilyGrouper.AssignFamilies(keys);
        Assert.Equal(keys.Length, map.Count);
        // Distinct source keys remain — family is metadata only.
        Assert.Equal(8, map.Keys.Distinct().Count());
    }
}
