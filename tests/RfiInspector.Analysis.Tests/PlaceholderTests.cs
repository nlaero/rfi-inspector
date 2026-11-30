using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class PlaceholderTests
{
    [Fact]
    public void AnalysisPlaceholder_HasStatus()
    {
        Assert.False(string.IsNullOrWhiteSpace(AnalysisPlaceholder.Status));
    }
}
