namespace VaultTube.Core.Models;

/// <summary>An entry in the quality dropdown. A null <see cref="Format"/> means "pick the best automatically".</summary>
public sealed record QualityOption(string Label, StreamFormat? Format)
{
    public static QualityOption Auto { get; } = new("Best available", null);

    public override string ToString() => Label;
}
