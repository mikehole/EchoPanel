using System.Security.Cryptography.X509Certificates;
using EchoPanel.Core.Link;

namespace EchoPanel.Core.Tests;

public sealed class PairingCodeTests
{
    const string Fingerprint = "9F86D081884C7D659A2FEAA0C55AD015A3BF4F1B2B0B822CD15D6C15B0F00A08";
    const string Other = "60303AE22B998861BCE3B28F33EEC1BE758A213C86C93C076DBE9F558C11C752";

    [Fact]
    public void Both_sides_work_out_the_same_six_digits()
    {
        var nc = PairingCode.NewNonce();
        var ns = PairingCode.NewNonce();
        var code = PairingCode.Code(Fingerprint, nc, ns);
        Assert.Matches("^[0-9]{6}$", code);
        Assert.Equal(code, PairingCode.Code(Fingerprint.ToLowerInvariant(), nc, ns)); // hex case doesn't matter
    }

    [Fact]
    public void Another_certificate_gives_other_digits()
    {
        // Across many tries, so an accidental 1-in-a-million match can't make this flaky.
        var differ = Enumerable.Range(0, 50).Count(_ =>
        {
            var nc = PairingCode.NewNonce();
            var ns = PairingCode.NewNonce();
            return PairingCode.Code(Fingerprint, nc, ns) != PairingCode.Code(Other, nc, ns);
        });
        Assert.True(differ >= 49);
    }

    [Fact]
    public void A_commitment_matches_only_its_own_number_and_certificate()
    {
        var nc = PairingCode.NewNonce();
        var commitment = PairingCode.Commit(Fingerprint, nc);
        Assert.True(PairingCode.Matches(commitment, Fingerprint, nc));
        Assert.True(PairingCode.Matches(commitment.ToLowerInvariant(), Fingerprint, nc));
        Assert.False(PairingCode.Matches(commitment, Other, nc));
        Assert.False(PairingCode.Matches(commitment, Fingerprint, PairingCode.NewNonce()));
        Assert.False(PairingCode.Matches(null, Fingerprint, nc));
        Assert.False(PairingCode.Matches("", Fingerprint, nc));
    }

    [Fact]
    public void The_commitment_gives_away_nothing_of_the_code()
    {
        var nc = PairingCode.NewNonce();
        Assert.DoesNotContain(nc, PairingCode.Commit(Fingerprint, nc));
        Assert.Equal(64, PairingCode.Commit(Fingerprint, nc).Length); // a SHA-256 in hex
    }

    [Fact]
    public void The_certificate_is_ECDSA_with_its_key_and_a_stable_fingerprint()
    {
        var bytes = LinkCertificate.Create();
        using var a = LinkCertificate.Load(bytes);
        using var b = LinkCertificate.Load(bytes);
        Assert.True(a.HasPrivateKey);
        Assert.NotNull(a.GetECDsaPublicKey());
        Assert.Equal(LinkCertificate.Fingerprint(a), LinkCertificate.Fingerprint(b));
        Assert.Matches("^[0-9A-F]{64}$", LinkCertificate.Fingerprint(a));
        Assert.True(a.NotBefore < DateTime.Now && a.NotAfter > DateTime.Now.AddYears(29));
        Assert.NotEqual(LinkCertificate.Fingerprint(a), LinkCertificate.Fingerprint(LinkCertificate.Load(LinkCertificate.Create())));
    }
}
