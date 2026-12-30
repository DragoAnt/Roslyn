namespace DragoAnt.Roslyn.Testing;

/// <summary>A check failed. The message says what went wrong and how to repeat it.</summary>
public sealed class RoslynTestingException : Exception
{
    internal RoslynTestingException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
