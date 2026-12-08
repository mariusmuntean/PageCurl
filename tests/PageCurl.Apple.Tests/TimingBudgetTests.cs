using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

/// <summary>
/// Deterministic checks of the timing policy (<see cref="TimingBudget"/>) with
/// fixed samples: no UI, no clocks. Strict judging fails on a single outlier;
/// hosted judging passes when the median is within budget and fails when it
/// is over, logging every over-budget sample either way.
/// </summary>
internal static class TimingBudgetTests
{
    private static readonly TimingLimit[] Limits = [new("queue", 150), new("paint", 250)];

    public static void Run(List<string> results)
    {
        Require(TimingBudget.Parse(null) == TimingJudging.Strict && TimingBudget.Parse("") == TimingJudging.Strict
                && TimingBudget.Parse("median") == TimingJudging.HostedMedian,
            "Timing judging did not parse.");
        Require(Throws(() => TimingBudget.Parse("mean")), "An unknown timing judging was accepted.");
        Require(TimingBudget.Samples(TimingJudging.Strict) == 1 && TimingBudget.Samples(TimingJudging.HostedMedian) == 5,
            "Once-per-run checks take the wrong number of samples.");
        Require(TimingBudget.Median([3, 1, 2]) == 2 && TimingBudget.Median([4, 1, 3, 2]) == 2.5,
            "Median is wrong.");

        // One outlier (paint 300) among samples whose medians are within budget.
        double[][] outlier = [[10, 40], [12, 50], [11, 300], [9, 45], [14, 55], [10, 60]];
        Require(!TimingBudget.Passes(TimingJudging.Strict, Limits, outlier), "Strict judging passed a single outlier.");
        Require(TimingBudget.Passes(TimingJudging.HostedMedian, Limits, outlier), "A median within budget failed.");
        // The budget is exclusive, as in the checks (value < limit).
        Require(!TimingBudget.Passes(TimingJudging.Strict, Limits, [[150, 10]]), "A value at its budget passed.");
        // Medians over budget: paint 260, 270, 40, 300, 280 has median 270.
        double[][] slow = [[10, 260], [10, 270], [10, 40], [10, 300], [10, 280]];
        Require(!TimingBudget.Passes(TimingJudging.HostedMedian, Limits, slow), "A median over budget passed.");

        var strictLog = new List<string>();
        var strict = new TimingCheck("Strict probe", TimingJudging.Strict, Limits);
        Require(strict.Add("sample 1", strictLog, 10, 40) && !strict.Add("sample 2", strictLog, 11, 300),
            "A strict check did not fail on its over-budget sample.");

        var hostedLog = new List<string>();
        var hosted = new TimingCheck("Hosted probe", TimingJudging.HostedMedian, Limits);
        for (var i = 0; i < outlier.Length; i++)
            Require(hosted.Add($"sample {i + 1}", hostedLog, outlier[i]), "A hosted check failed before its median.");
        Require(hosted.Finish(hostedLog), "A hosted check with a median within budget failed.");
        Require(hostedLog.Count(line => line.StartsWith("WARN Hosted probe sample 3 over budget (hosted, judged by median): paint=300.0 (<250)", StringComparison.Ordinal)) == 1
                && hostedLog.Count(line => line.StartsWith("WARN", StringComparison.Ordinal)) == 1
                && hostedLog.Any(line => line == "TIMING_MEDIAN Hosted probe samples=6 queue=10.5 (<150) paint=52.5 (<250)"),
            "A hosted check did not log its over-budget sample and medians: " + string.Join(" | ", hostedLog));

        var failing = new TimingCheck("Slow probe", TimingJudging.HostedMedian, Limits);
        foreach (var sample in slow) failing.Add("sample", hostedLog, sample);
        Require(!failing.Finish(hostedLog), "A hosted check with a median over budget passed.");

        var onceLog = new List<string>();
        Require(!TimingBudget.Once(TimingJudging.Strict, "First open of Probe", onceLog, Limits, 10, 260)
                && onceLog.Count == 0, "A strict once-per-run check passed over budget.");
        Require(TimingBudget.Once(TimingJudging.HostedMedian, "First open of Probe", onceLog, Limits, 10, 260)
                && onceLog.SequenceEqual(["WARN First open of Probe over budget (hosted, single sample, warning only): paint=260.0 (<250)"]),
            "A hosted once-per-run check did not warn: " + string.Join(" | ", onceLog));

        results.Add("PASS timing policy: strict judging fails on one outlier; hosted judging passes a median within budget, fails a median over budget and logs every over-budget sample");
    }

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (InvalidOperationException) { return true; }
    }
}
