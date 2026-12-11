using Avalonia;

using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Behaviors;

namespace AtomicArt.Desktop.Tests.Behaviors;

public sealed class ChromiumAutoScrollPhysicsTests
{
    [Theory]
    [InlineData(0d, 0d)]
    [InlineData(15d, 0d)]
    [InlineData(-15d, 0d)]
    [InlineData(16d, 17.82888d)]
    [InlineData(30d, 71.07662d)]
    [InlineData(100d, 1004.75457d)]
    [InlineData(-100d, -1004.75457d)]
    [InlineData(1000000000d, 50000000d)]
    public void CalculateVelocity_WithChromiumReferenceDistances_MatchesItsFixedVelocityCurve(double distance, double expected)
    {
        Vector result = ChromiumAutoScrollPhysics.CalculateVelocity(new Vector(distance, distance));

        result.X.Should().BeApproximately(expected, 0.001d);
        result.Y.Should().BeApproximately(expected, 0.001d);
    }
}
