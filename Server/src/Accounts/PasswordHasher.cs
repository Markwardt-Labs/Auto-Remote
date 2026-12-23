namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Turns passwords into what is stored of them, and checks a password against it.
/// </summary>
internal interface IPasswordHasher
{
    /// <summary>
    /// Makes what is stored of a password.
    /// </summary>
    /// <param name="password">The password.</param>
    /// <returns>The salted hash, with what it was made with.</returns>
    string Hash(string password);

    /// <summary>
    /// Checks a password, which takes as long when nothing is stored.
    /// </summary>
    /// <param name="password">The password.</param>
    /// <param name="stored">What <see cref="Hash" /> made of the right one, or <see langword="null" /> when there is none.</param>
    /// <returns><see langword="true" /> if it is the right one.</returns>
    bool Verify(string password, string? stored);
}

/// <inheritdoc />
internal sealed class PasswordHasher(int iterations = 210_000) : IPasswordHasher
{
    private readonly int saltLength = 16;

    private readonly int hashLength = 32;

    /// <inheritdoc />
    public string Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(saltLength);
        return $"{iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(Derive(password, salt, iterations))}";
    }

    /// <inheritdoc />
    public bool Verify(string password, string? stored)
    {
        string[] parts = stored?.Split('.') ?? [];

        if (parts.Length != 3 || !int.TryParse(parts[0], out int rounds) || rounds < 1)
        {
            Derive(password, new byte[saltLength], iterations);
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Derive(password, Convert.FromBase64String(parts[1]), rounds), Convert.FromBase64String(parts[2]));
    }

    private byte[] Derive(string password, byte[] salt, int rounds) => Rfc2898DeriveBytes.Pbkdf2(password, salt, rounds, HashAlgorithmName.SHA512, hashLength);
}
