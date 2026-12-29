using Privon.Core;
using Privon.Detection.Restoration;

namespace Privon.Detection.Tests;

/// <summary>0.6.0 (docs/lifetime.md §2, T-M5): a session that is found to be over is discarded in the same step, so a new session that another
/// operation starts at that moment is never discarded with it. Every value here is synthetic.</summary>
public sealed class SessionExpiryRaceTests
{
    private const int Rounds = 20_000;

    [Fact]
    public void T_M5_AnExpiryThatRunsBesideANewProtectionNeverDropsTheNewValue()
    {
        var now = new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
        var letters = new[] { "KRTWMB", "PLQZXC" };
        int next = 0;
        var vault = new SessionVault(() => now, () => letters[Interlocked.Increment(ref next) % 2]);
        using var start = new Barrier(2);
        using var done = new Barrier(2);
        bool stop = false;

        var timer = new Thread(() =>
        {
            while (true)
            {
                start.SignalAndWait();
                if (Volatile.Read(ref stop)) return;
                vault.ExpireIfIdle();
                done.SignalAndWait();
            }
        });
        timer.Start();

        int lost = 0;
        try
        {
            for (int round = 0; round < Rounds; round++)
            {
                Remember(vault, "old-value");
                now += TimeSpan.FromHours(5);      // the session above is over for both threads

                start.SignalAndWait();
                Thread.SpinWait(round % 64);
                var token = Remember(vault, "new-value");
                done.SignalAndWait();

                if (vault.Plan(token).RestoredCount != 1) lost++;
            }
        }
        finally
        {
            Volatile.Write(ref stop, true);
            start.SignalAndWait();
            timer.Join();
        }

        Assert.Equal(0, lost);
    }

    private static string Remember(SessionVault vault, string value)
    {
        var candidate = new DetectionCandidate(PiiType.Phone, new RawSpan(0, value.Length), RiskLevel.Level2, DetectionConfidence.High,
            new CanonicalValue(PiiType.Phone, value), "Synthetic", DetectorId: DetectorId.Create("test.value"), Evidence: ResolutionEvidence.NotModelled, ResolutionRank: 0);
        var decision = new CandidatePolicyDecision(new EvaluatedCandidate(candidate, TrustState.Untrusted), CandidateDisposition.Protect);
        var assignments = AliasAssigner.Assign([decision], vault.CreateAliasMap(ReplacementLanguage.ContractDefault));
        var written = AliasReplacer.Apply(value, assignments, ReplacementLanguage.ContractDefault);
        vault.RecordWrite(value, written, assignments);
        return written;
    }
}
