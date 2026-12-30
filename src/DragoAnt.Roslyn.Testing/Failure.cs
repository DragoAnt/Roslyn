namespace DragoAnt.Roslyn.Testing;

/// <summary>One thing that does not hold. Two failures with the same <see cref="Kind"/> are the same defect, which the search for the smallest code needs.</summary>
internal sealed class Failure(string kind, string message, string? after = null, Exception? inner = null) : Exception(message, inner)
{
    public const string Hangs = "hangs";

    public string Kind => kind;

    public string? After => after;
}
