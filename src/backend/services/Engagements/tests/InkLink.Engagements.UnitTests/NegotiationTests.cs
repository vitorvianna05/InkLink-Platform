using InkLink.Engagements.Application.Negotiations;
using InkLink.Engagements.Domain;

namespace InkLink.Engagements.UnitTests;

public sealed class NegotiationTests
{
    private static Engagement New() => Engagement.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, "Ideia", "Braço", 12, "{}", Guid.NewGuid(), "fingerprint", DateTimeOffset.UtcNow);
    private static Proposal Offer(Engagement e) => Proposal.Create(e.Id, Guid.NewGuid(), "hash", "Sessão", 300, DateTimeOffset.UtcNow);

    [Fact]
    public void V3_snapshot_preserves_legacy_studio_without_rewriting_history()
    {
        var legacy = View(new CatalogSnapshot(Guid.NewGuid(), "Artista", "Estúdio antigo", "São Paulo", 300, null));
        var current = EngagementViewV3.From(legacy);
        Assert.Empty(current.Catalog.Studios);
        Assert.Equal("Estúdio antigo", current.Catalog.LegacyStudio);
        Assert.Equal("Estúdio antigo", legacy.Catalog.Studio);
    }

    [Fact]
    public void V3_snapshot_keeps_all_association_ids_and_names()
    {
        var studios = new[] { new StudioSnapshot(Guid.CreateVersion7(), "Central"), new StudioSnapshot(Guid.CreateVersion7(), "Zona Sul") };
        var current = EngagementViewV3.From(View(new CatalogSnapshot(Guid.NewGuid(), "Artista", "Central", "São Paulo", 300, null, studios)));
        Assert.Equal(studios, current.Catalog.Studios);
        Assert.Null(current.Catalog.LegacyStudio);
    }

    private static EngagementView View(CatalogSnapshot snapshot) => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Ideia", "Braço", 12,
        snapshot, "Negotiating", DateTimeOffset.UtcNow, 1, null, null);

    [Fact]
    public void New_request_can_negotiate_before_acceptance()
    {
        var engagement = New();
        Assert.Equal(EngagementState.Negotiating, engagement.State);
        Assert.Null(engagement.CurrentProposalId);
        Assert.Equal(1, engagement.Revision);
    }

    private static (Engagement Engagement, Proposal Proposal, Guid Charge) Held()
    {
        var e = New(); var p = Offer(e); e.Present(p, null); var charge = Guid.CreateVersion7();
        e.HoldForPayment(p, charge);
        return (e, p, charge);
    }

    [Fact]
    public void Replacement_preserves_history_and_prevents_paying_old_proposal()
    {
        var e = New(); var first = Offer(e); var second = Offer(e);
        e.Present(first, null); e.Present(second, first);
        Assert.Equal(ProposalState.Superseded, first.State);
        Assert.Equal(second.Id, e.CurrentProposalId);
        var error = Assert.Throws<InvalidOperationException>(() => e.HoldForPayment(first, Guid.CreateVersion7()));
        Assert.Equal("engagements.proposal_not_payable", error.Message);
        var charge = Guid.CreateVersion7();
        e.HoldForPayment(second, charge);
        Assert.True(e.CompletePayment(second, charge, DateTimeOffset.UtcNow));
        Assert.Equal(ProposalState.Accepted, second.State);
        Assert.Equal(EngagementState.Agreed, e.State);
    }

    [Fact]
    public void Hold_blocks_replacement_other_charges_and_closure_until_released()
    {
        var (e, p, charge) = Held();
        var revision = e.Revision;
        Assert.Equal(ProposalState.PaymentPending, p.State);
        Assert.True(e.IsPaymentPending);
        e.HoldForPayment(p, charge);
        Assert.Equal(revision, e.Revision);
        Assert.Equal("engagements.proposal_payment_in_progress", Assert.Throws<InvalidOperationException>(() => e.HoldForPayment(p, Guid.CreateVersion7())).Message);
        Assert.Equal("engagements.proposal_payment_in_progress", Assert.Throws<InvalidOperationException>(() => e.Present(Offer(e), p)).Message);
        Assert.Equal("engagements.payment_pending", Assert.Throws<InvalidOperationException>(e.BeginClosing).Message);
        Assert.False(e.ReleasePayment(p, Guid.CreateVersion7()));
        Assert.Equal(ProposalState.PaymentPending, p.State);
        Assert.True(e.ReleasePayment(p, charge));
        Assert.False(e.ReleasePayment(p, charge));
        Assert.Equal(ProposalState.Pending, p.State);
        Assert.False(e.IsPaymentPending);
        e.Present(Offer(e), p);
        Assert.Equal(ProposalState.Superseded, p.State);
    }

    [Fact]
    public void Payment_completes_acceptance_once_with_paid_instant_and_freezes_negotiation()
    {
        var (e, p, charge) = Held();
        var paidAt = EngagementRules.Instant(DateTimeOffset.UtcNow);
        Assert.True(e.CompletePayment(p, charge, paidAt));
        var revision = e.Revision;
        Assert.False(e.CompletePayment(p, charge, paidAt.AddDays(1)));
        Assert.Equal(paidAt, p.AcceptedAt); Assert.Equal(revision, e.Revision);
        Assert.Equal(EngagementState.Agreed, e.State);
        Assert.False(e.ReleasePayment(p, charge));
        Assert.Throws<InvalidOperationException>(() => e.Present(Offer(e), p));
        Assert.Throws<InvalidOperationException>(() => e.CompletePayment(p, Guid.CreateVersion7(), paidAt));
    }

    [Fact]
    public void Payment_without_matching_hold_is_a_contract_error()
    {
        var e = New(); var p = Offer(e); e.Present(p, null);
        Assert.Throws<InvalidOperationException>(() => e.CompletePayment(p, Guid.CreateVersion7(), DateTimeOffset.UtcNow));
        Assert.Equal(ProposalState.Pending, p.State);
    }

    [Fact]
    public void Holding_other_engagement_does_not_modify_current_one()
    {
        var e = New(); var other = New(); var p = Offer(other); other.Present(p, null);
        Assert.Throws<InvalidOperationException>(() => e.HoldForPayment(p, Guid.CreateVersion7()));
        Assert.Equal(EngagementState.Negotiating, e.State);
        Assert.Equal(ProposalState.Pending, p.State);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(300.01)]
    [InlineData(12.123)]
    public void Invalid_size_is_rejected(decimal size) => Assert.Throws<InvalidEngagementData>(() =>
        Engagement.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, "Ideia", "Braço", size, "{}", Guid.NewGuid(), "hash", DateTimeOffset.UtcNow));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10000000)]
    [InlineData(12.123)]
    public void Invalid_price_is_rejected(decimal amount) => Assert.Throws<InvalidEngagementData>(() =>
        Proposal.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", "Descrição", amount, DateTimeOffset.UtcNow));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_text_is_rejected(string text) => Assert.Throws<InvalidEngagementData>(() => EngagementRules.Text(text, "idea", 4000));

    [Fact]
    public void Presenting_foreign_previous_proposal_cannot_mutate_another_engagement()
    {
        var first = New(); var foreign = Offer(first); first.Present(foreign, null);
        var second = New(); var revision = second.Revision;
        Assert.Throws<InvalidOperationException>(() => second.Present(Offer(second), foreign));
        Assert.Equal(ProposalState.Pending, foreign.State);
        Assert.Null(second.CurrentProposalId);
        Assert.Equal(revision, second.Revision);
    }

    [Fact]
    public void Re_presenting_current_or_superseded_proposal_is_rejected_without_mutation()
    {
        var e = New(); var first = Offer(e); e.Present(first, null); var revision = e.Revision;
        Assert.Throws<InvalidOperationException>(() => e.Present(first, first));
        Assert.Equal(ProposalState.Pending, first.State); Assert.Equal(revision, e.Revision);
        var second = Offer(e); e.Present(second, first); revision = e.Revision;
        Assert.Throws<InvalidOperationException>(() => e.Present(first, second));
        Assert.Equal(second.Id, e.CurrentProposalId); Assert.Equal(ProposalState.Pending, second.State); Assert.Equal(revision, e.Revision);
    }

    [Fact]
    public void Input_length_is_checked_before_trimming_to_match_the_schema()
    {
        Assert.Throws<InvalidEngagementData>(() => EngagementRules.Text(new string(' ', 4000) + "x", "idea", 4000));
        Assert.Equal("x", EngagementRules.Text(" x ", "idea", 4000));
    }

    [Fact]
    public void Self_service_is_rejected()
    {
        var account = Guid.NewGuid();
        Assert.Throws<InvalidEngagementData>(() => Engagement.Create(account, account, Guid.NewGuid(), null, "Ideia", "Braço", 12, "{}", Guid.NewGuid(), "hash", DateTimeOffset.UtcNow));
    }
}
