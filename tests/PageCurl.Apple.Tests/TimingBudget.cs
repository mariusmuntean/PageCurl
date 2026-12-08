using System.Globalization;

namespace PageCurl.Apple.Tests;

/// <summary>How the fixture judges its response-time budgets.</summary>
internal enum TimingJudging
{
    /// <summary>Locally and on manual runs: every sample must be within budget.</summary>
    Strict,

    /// <summary>
    /// Hosted pull-request CI (<c>PAGECURL_FIXTURE_HOSTED_TIMING=median</c>): a
    /// repeated check is judged by the median of its samples in the run against
    /// the same budgets, and every over-budget sample is still logged.
    /// </summary>
    HostedMedian,
}

/// <summary>One budget of a timing check: a measured value must stay below <see cref="LimitMs"/>.</summary>
internal readonly record struct TimingLimit(string Name, double LimitMs);

/// <summary>
/// The fixture's timing policy. Budgets never change with the mode; only how
/// a run's samples are judged against them does. See docs/testing.md.
/// </summary>
internal static class TimingBudget
{
    public const string Variable = "PAGECURL_FIXTURE_HOSTED_TIMING";

    /// <summary>The scene-switch budget for a scene's first open: handler below 150 ms, next dispatch below 250 ms.</summary>
    public static readonly TimingLimit[] FirstOpenLimits = [new("handler", 150), new("dispatch", 250)];

    /// <summary>Samples a check that measures once per run takes on hosted CI.</summary>
    public const int HostedSamples = 5;

    public static TimingJudging Judging { get; } = Parse(Environment.GetEnvironmentVariable(Variable));

    public static TimingJudging Parse(string? value) => value switch
    {
        null or "" => TimingJudging.Strict,
        "median" => TimingJudging.HostedMedian,
        _ => throw new InvalidOperationException($"{Variable}={value} is not supported: use \"median\" or leave it unset."),
    };

    /// <summary>Samples a once-per-run check takes: one strictly, <see cref="HostedSamples"/> on hosted CI.</summary>
    public static int Samples(TimingJudging judging) => judging == TimingJudging.HostedMedian ? HostedSamples : 1;

    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0) throw new ArgumentException("A median needs at least one sample.", nameof(values));
        var sorted = values.Order().ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>
    /// The judging rule: strictly, every sample of every limit is below it; on
    /// hosted CI, the median of each limit's samples is below it.
    /// </summary>
    public static bool Passes(TimingJudging judging, IReadOnlyList<TimingLimit> limits, IReadOnlyList<double[]> samples)
    {
        if (samples.Count == 0) throw new ArgumentException("A timing check needs at least one sample.", nameof(samples));
        for (var i = 0; i < limits.Count; i++)
        {
            var values = samples.Select(sample => sample[i]).ToArray();
            var within = judging == TimingJudging.Strict
                ? values.All(value => value < limits[i].LimitMs)
                : Median(values) < limits[i].LimitMs;
            if (!within) return false;
        }
        return true;
    }

    /// <summary>The over-budget values of one sample, or <c>null</c> when it is within every budget.</summary>
    public static string? OverBudget(IReadOnlyList<TimingLimit> limits, IReadOnlyList<double> values)
    {
        var over = limits.Select((limit, i) => (limit, value: values[i]))
            .Where(item => item.value >= item.limit.LimitMs)
            .Select(item => Format(item.limit, item.value))
            .ToArray();
        return over.Length == 0 ? null : string.Join(" ", over);
    }

    /// <summary>
    /// A check measured once per run that cannot be repeated meaningfully in
    /// the same process (a scene's first open). Strictly it must be within
    /// budget; on hosted CI an over-budget sample is logged as a warning only.
    /// Returns <c>false</c> only when the check fails.
    /// </summary>
    public static bool Once(TimingJudging judging, string check, List<string> results, IReadOnlyList<TimingLimit> limits, params double[] values)
    {
        var over = OverBudget(limits, values);
        if (over is null) return true;
        if (judging == TimingJudging.Strict) return false;
        results.Add($"WARN {check} over budget (hosted, single sample, warning only): {over}");
        return true;
    }

    internal static string Format(TimingLimit limit, double value) =>
        string.Create(CultureInfo.InvariantCulture, $"{limit.Name}={value:F1} (<{limit.LimitMs:F0})");
}

/// <summary>A repeated timing check: several samples of the same values against the same budgets.</summary>
internal sealed class TimingCheck(string name, TimingJudging judging, params TimingLimit[] limits)
{
    private readonly List<double[]> _samples = [];

    public string Name => name;

    /// <summary>
    /// Records one sample. Returns <c>false</c> when the check fails now: strictly,
    /// any value at or over its budget. On hosted CI an over-budget sample is
    /// logged and judged later by <see cref="Finish"/>, so this returns <c>true</c>.
    /// </summary>
    public bool Add(string label, List<string> results, params double[] values)
    {
        if (values.Length != limits.Length)
            throw new ArgumentException($"{name} takes {limits.Length} values per sample.", nameof(values));
        _samples.Add(values);
        var over = TimingBudget.OverBudget(limits, values);
        if (over is null) return true;
        if (judging == TimingJudging.Strict) return false;
        results.Add($"WARN {name} {label} over budget (hosted, judged by median): {over}");
        return true;
    }

    /// <summary>
    /// On hosted CI, logs the medians and returns whether each is below its
    /// budget. Strict checks were judged sample by sample in <see cref="Add"/>.
    /// </summary>
    public bool Finish(List<string> results)
    {
        if (judging == TimingJudging.Strict) return true;
        var medians = limits.Select((limit, i) => TimingBudget.Format(limit, TimingBudget.Median(_samples.Select(sample => sample[i]).ToArray())));
        results.Add($"TIMING_MEDIAN {name} samples={_samples.Count} {string.Join(" ", medians)}");
        return TimingBudget.Passes(judging, limits, _samples);
    }

    public string MedianFailure =>
        $"{name} exceeded its response budget (hosted, judged by median of {_samples.Count} samples).";
}
