using Products.API.Auth;

namespace Product.API.Auth.Test;

[TestFixture]
public class PasswordHasherTests
{
  [Test]
  public void Verify_WithTheSamePassword_Succeeds()
  {
    var (hash, salt) = PasswordHasher.Hash("S3cret-passw0rd");

    PasswordHasher.Verify("S3cret-passw0rd", hash, salt).Should().BeTrue();
  }

  [Test]
  public void Verify_WithAnotherPassword_Fails()
  {
    var (hash, salt) = PasswordHasher.Hash("S3cret-passw0rd");

    PasswordHasher.Verify("s3cret-passw0rd", hash, salt).Should().BeFalse();
  }

  [Test]
  public void Hash_NeverStoresThePasswordAndUsesAFreshSaltEveryTime()
  {
    var first = PasswordHasher.Hash("S3cret-passw0rd");
    var second = PasswordHasher.Hash("S3cret-passw0rd");

    first.Hash.Should().NotContain("S3cret-passw0rd");
    first.Salt.Should().NotBe(second.Salt);
    first.Hash.Should().NotBe(second.Hash);
  }

  [TestCase("plaintext-password")]
  [TestCase("md5$1$AAAA")]
  [TestCase("pbkdf2-sha256$abc$AAAA")]
  [TestCase("pbkdf2-sha256$1$not-base64!!")]
  // An absurd iteration count must be refused instead of burning CPU.
  [TestCase("pbkdf2-sha256$2000000000$AAAA")]
  public void Verify_WithMalformedStoredHash_ReturnsFalse(string stored)
  {
    PasswordHasher.Verify("anything", stored, Convert.ToBase64String(new byte[16])).Should().BeFalse();
  }

  [Test]
  public void Verify_WithMalformedSalt_ReturnsFalse()
  {
    var (hash, _) = PasswordHasher.Hash("S3cret-passw0rd");

    PasswordHasher.Verify("S3cret-passw0rd", hash, "not base64!").Should().BeFalse();
  }
}