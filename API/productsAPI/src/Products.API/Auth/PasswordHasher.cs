using System.Security.Cryptography;

namespace Products.API.Auth;

/// <summary>
/// PBKDF2-HMAC-SHA256 password hashing. The hash is stored as "pbkdf2-sha256$iterations$key" in User.Password
/// and the random salt in User.Salt, so the cost can be raised later without breaking existing hashes.
/// </summary>
public static class PasswordHasher
{
  private const string Algorithm = "pbkdf2-sha256";
  private const int SaltSize = 16;
  private const int KeySize = 32;
  private const int Iterations = 600_000;
  private const int MaxAcceptedIterations = 5_000_000;

  private static readonly Lazy<(string Hash, string Salt)> Decoy = new(() => Hash("decoy-password-for-timing"));

  public static (string Hash, string Salt) Hash(string password)
  {
    var salt = RandomNumberGenerator.GetBytes(SaltSize);
    var key = Derive(password, salt, Iterations);

    return ($"{Algorithm}${Iterations}${Convert.ToBase64String(key)}", Convert.ToBase64String(salt));
  }

  public static bool Verify(string password, string storedHash, string storedSalt)
  {
    var parts = storedHash.Split('$');

    if (parts.Length != 3 || parts[0] != Algorithm ||
        !int.TryParse(parts[1], out var iterations) || iterations < 1 || iterations > MaxAcceptedIterations)
      return false;

    byte[] salt;
    byte[] expected;

    try
    {
      salt = Convert.FromBase64String(storedSalt);
      expected = Convert.FromBase64String(parts[2]);
    }
    catch (FormatException)
    {
      return false;
    }

    return CryptographicOperations.FixedTimeEquals(Derive(password, salt, iterations, expected.Length), expected);
  }

  /// <summary>
  /// Spends the same time as a real verification so unknown accounts cannot be told apart by response time.
  /// </summary>
  public static void VerifyDecoy(string password) => Verify(password, Decoy.Value.Hash, Decoy.Value.Salt);

  private static byte[] Derive(string password, byte[] salt, int iterations, int keySize = KeySize) =>
    Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, keySize);
}