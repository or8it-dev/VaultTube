namespace VaultTube.Core.Services;

/// <summary>Easing curves: each maps progress 0..1 to 0..1.</summary>
public static class Easing
{
    public static double Clamp01(double t) => t < 0 ? 0 : t > 1 ? 1 : t;

    public static double Linear(double t) => Clamp01(t);

    /// <summary>Fast start, long gentle landing.</summary>
    public static double OutCubic(double t)
    {
        var u = 1 - Clamp01(t);
        return 1 - u * u * u;
    }

    /// <summary>Gentle start and landing, quick in the middle.</summary>
    public static double InOutCubic(double t)
    {
        t = Clamp01(t);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    public static double Lerp(double a, double b, double t) => a + (b - a) * t;
}

/// <summary>
/// A number that glides to its target instead of jumping. Retargeting mid-flight starts from where it is now,
/// so reversing a half-finished animation never snaps.
/// </summary>
public sealed class Tween
{
    private readonly double _seconds;
    private readonly Func<double, double> _ease;
    private double _from;
    private double _elapsed;

    public Tween(double value, double seconds = 0.3, Func<double, double>? ease = null)
    {
        Value = Target = _from = value;
        _seconds = Math.Max(0.001, seconds);
        _ease = ease ?? Easing.OutCubic;
    }

    public double Value { get; private set; }
    public double Target { get; private set; }
    public bool IsMoving { get; private set; }

    public void MoveTo(double target)
    {
        if (target == Target) return;
        _from = Value;
        Target = target;
        _elapsed = 0;
        IsMoving = true;
    }

    /// <summary>Goes straight to a value (used when there is nothing on screen to animate).</summary>
    public void Jump(double value)
    {
        Value = Target = _from = value;
        IsMoving = false;
    }

    /// <summary>Advances by <paramref name="dt"/> seconds. Returns true when the value changed.</summary>
    public bool Step(double dt)
    {
        if (!IsMoving) return false;

        _elapsed += Math.Max(0, dt);
        var p = Math.Min(1, _elapsed / _seconds);
        Value = p >= 1 ? Target : Easing.Lerp(_from, Target, _ease(p));
        if (p >= 1) IsMoving = false;
        return true;
    }
}
