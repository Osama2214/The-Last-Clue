using System.Security.Cryptography;

namespace LastClue.Application.Cases;

/// <summary>Injectable randomness so selection tests can force every branch.</summary>
public interface IRandom
{
    /// <summary>Returns a non-negative random integer below <paramref name="exclusiveUpperBound"/>.</summary>
    int NextInt(int exclusiveUpperBound);
}

/// <summary>Cryptographically secure production implementation.</summary>
public sealed class SecureRandom : IRandom
{
    public int NextInt(int exclusiveUpperBound) => RandomNumberGenerator.GetInt32(exclusiveUpperBound);
}
