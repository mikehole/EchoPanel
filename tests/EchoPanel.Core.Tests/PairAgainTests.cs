using EchoPanel.Core.Link;

namespace EchoPanel.Core.Tests;

public class PairAgainTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Lost_only_after_two_minutes_without_the_pc()
    {
        var watch = new LinkWatch();
        watch.Disconnected(T0);
        Assert.False(watch.IsLost(T0 + TimeSpan.FromSeconds(119)));
        Assert.True(watch.IsLost(T0 + TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void Never_disconnected_is_not_lost()
    {
        Assert.False(new LinkWatch().IsLost(T0));
    }

    [Fact]
    public void Reconnecting_clears_lost()
    {
        var watch = new LinkWatch();
        watch.Disconnected(T0);
        watch.Connected();
        Assert.False(watch.IsLost(T0 + TimeSpan.FromMinutes(5)));

        watch.Disconnected(T0 + TimeSpan.FromMinutes(5));
        watch.Reset();
        Assert.False(watch.IsLost(T0 + TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void The_first_disconnect_counts()
    {
        var watch = new LinkWatch();
        watch.Disconnected(T0);
        watch.Disconnected(T0 + TimeSpan.FromSeconds(90));
        Assert.True(watch.IsLost(T0 + TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void Status_reads_cant_find_the_pc_when_lost()
    {
        Assert.Equal("Can't find Legion", LinkWatch.Status("Kitchen", "Legion", lost: true));
        Assert.Equal("Can't find your PC", LinkWatch.Status("Kitchen", null, lost: true));
        Assert.Equal("Kitchen", LinkWatch.Status("Kitchen", "Legion", lost: false));
    }

    const string Here = "9f0ffa489b7f4c56a9159e4587959322";
    const string Gone = "0123456789abcdef0123456789abcdef";

    [Fact]
    public void Offer_for_the_paired_companion_is_ignored()
    {
        Assert.Equal(PairOfferStep.Ignore, PairOffer.Decide(Here, Here));
    }

    [Fact]
    public void Offer_to_an_unpaired_show_pairs_now()
    {
        Assert.Equal(PairOfferStep.PairNow, PairOffer.Decide(Here, null));
    }

    [Fact]
    public void Offer_from_another_companion_asks()
    {
        Assert.Equal(PairOfferStep.Ask, PairOffer.Decide(Here, Gone));
    }

    [Fact]
    public void Offer_while_already_pairing_is_ignored()
    {
        Assert.Equal(PairOfferStep.Ignore, PairOffer.Decide(Here, null, pairing: true));
        Assert.Equal(PairOfferStep.PairNow, PairOffer.Decide(Here, null, pairing: false));
    }

    [Fact]
    public void Only_companion_ids_are_offers()
    {
        Assert.True(PairOffer.IsCompanionId(Here));
        Assert.False(PairOffer.IsCompanionId(Here.ToUpperInvariant()));
        Assert.False(PairOffer.IsCompanionId(Here[1..]));
        Assert.False(PairOffer.IsCompanionId("x; reboot"));
        Assert.False(PairOffer.IsCompanionId(null));
    }
}
