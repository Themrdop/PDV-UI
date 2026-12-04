using Products.API.Auth;

namespace Product.API.Auth.Test;

[TestFixture]
public class PkceTests
{
  [Test]
  public void ComputeChallenge_MatchesTheRfc7636TestVector()
  {
    // RFC 7636, Appendix B.
    Pkce.ComputeChallenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk")
        .Should().Be("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM");
  }

  [Test]
  public void Verify_RequiresTheMatchingVerifier()
  {
    var verifier = OAuthFlow.NewVerifier();
    var challenge = Pkce.ComputeChallenge(verifier);

    Pkce.Verify(verifier, challenge).Should().BeTrue();
    Pkce.Verify(OAuthFlow.NewVerifier(), challenge).Should().BeFalse();
  }

  [TestCase(42, false)]
  [TestCase(43, true)]
  [TestCase(128, true)]
  [TestCase(129, false)]
  public void IsValidVerifier_EnforcesTheLengthLimits(int length, bool expected)
  {
    Pkce.IsValidVerifier(new string('a', length)).Should().Be(expected);
  }

  [TestCase("has space aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
  [TestCase("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n")]
  [TestCase("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa+/")]
  [TestCase(null)]
  public void IsValidVerifier_RejectsForbiddenCharacters(string? verifier)
  {
    Pkce.IsValidVerifier(verifier).Should().BeFalse();
  }

  [Test]
  public void IsValidChallenge_RequiresExactlyABase64UrlSha256()
  {
    Pkce.IsValidChallenge(Pkce.ComputeChallenge(OAuthFlow.NewVerifier())).Should().BeTrue();
    Pkce.IsValidChallenge(new string('a', 42)).Should().BeFalse();
    Pkce.IsValidChallenge(new string('a', 44)).Should().BeFalse();
    Pkce.IsValidChallenge(new string('+', 43)).Should().BeFalse();
  }
}