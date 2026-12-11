using Avalonia;

namespace AtomicArt.Desktop.Behaviors;

internal static class ChromiumAutoScrollPhysics
{
    private const float DeadZoneRadius = 15f;
    private const float VelocityExponent = 2.2f;
    private const float VelocityMultiplier = 0.000008f;
    private const float MaximumFlingVelocity = 10000f;
    private const float FixedVelocityMultiplier = 5000f;

    internal static Vector CalculateVelocity(Vector distance)
    {
        return new Vector(CalculateComponent(distance.X), CalculateComponent(distance.Y));
    }

    private static double CalculateComponent(double distance)
    {
        if (!double.IsFinite(distance) || Math.Abs(distance) <= DeadZoneRadius)
        {
            return 0d;
        }

        float velocity = MathF.Min(MathF.Pow((float)Math.Abs(distance), VelocityExponent)
            * VelocityMultiplier, MaximumFlingVelocity);

        return velocity * FixedVelocityMultiplier * Math.Sign(distance);
    }
}
