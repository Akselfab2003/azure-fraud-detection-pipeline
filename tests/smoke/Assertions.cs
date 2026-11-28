namespace Smoke;

public sealed record CaseResult(string Name, string Expected, string Actual, bool Ok, long? LatencyMs, string? Reason);

public sealed record Summary(int Sent, int ExpectedFlagged, int ActualFlagged, int DeadLettered);

public sealed record Verdict(Summary Summary, IReadOnlyList<CaseResult> Cases, IReadOnlyList<string> Failures)
{
    public bool Passed => Failures.Count == 0 && Cases.Count > 0 && Cases.All(c => c.Ok);
}

public static class Assertions
{
    public static Verdict Check(
        IReadOnlyList<Message> messages, int sent, Dictionary<string, DateTimeOffset> sentAt, Collected collected)
    {
        var failures = new List<string>();
        var cases = new List<CaseResult>();

        foreach (var group in messages.GroupBy(m => m.CaseName))
        {
            if (group.Key == Scenarios.Malformed)
            {
                cases.Add(CheckMalformed(group.Single(), sentAt, collected, failures));
                continue;
            }

            // A case may need earlier transactions to set up history. They are checked too;
            // the last one is the transaction the case is about.
            var unique = group.DistinctBy(m => m.MessageId).ToList();
            var problems = unique
                .SelectMany((m, i) => CheckTransaction(m, collected)
                    .Select(p => $"{group.Key} (transaction {i + 1} of {unique.Count}): {p}"))
                .ToList();

            var subject = unique[^1];
            collected.Results.TryGetValue(subject.Transaction!.TransactionId, out var result);

            var expected = Describe(subject.ExpectFlagged);
            var actual = result is null ? "no result" : Describe(result.Decision != "Allow");

            if (group.Key == Scenarios.Duplicate)
            {
                expected = "1 alert";
                actual = result is null ? "no result" : result.Alerts == 1 ? "1 alert" : $"{result.Alerts} alerts";
                if (result is not null && result.Alerts != 1)
                    problems.Add($"{group.Key}: expected exactly 1 alert, got {result.Alerts}");
                if (collected.DeadLettered.ContainsKey(subject.MessageId))
                    problems.Add($"{group.Key}: the repeated message was dead-lettered");
            }

            failures.AddRange(problems);
            cases.Add(new CaseResult(
                group.Key,
                expected,
                actual,
                problems.Count == 0,
                Latency(sentAt, subject.MessageId, result?.SeenAt),
                result is { Reasons.Count: > 0 }
                    ? string.Join("; ", result.Reasons.Select(r => $"{r.Code}: {r.Detail}"))
                    : null));
        }

        var valid = messages.Where(m => m.Transaction is not null).DistinctBy(m => m.MessageId).ToList();
        if (collected.Results.Count != valid.Count)
            failures.Add($"counts: expected {valid.Count} results (one per unique valid transaction), found {collected.Results.Count}");

        var malformed = messages.Where(m => m.Transaction is null).Select(m => m.MessageId).ToHashSet();
        var strays = collected.DeadLettered.Keys.Count(id => !malformed.Contains(id));
        if (strays > 0)
            failures.Add($"dead-letter queue: {strays} valid message(s) from this run were dead-lettered");

        var summary = new Summary(
            Sent: sent,
            ExpectedFlagged: valid.Count(m => m.ExpectFlagged),
            ActualFlagged: collected.Results.Values.Count(r => r.Decision != "Allow"),
            DeadLettered: collected.DeadLettered.Count);

        return new Verdict(summary, cases, failures);
    }

    private static IEnumerable<string> CheckTransaction(Message message, Collected collected)
    {
        if (!collected.Results.TryGetValue(message.Transaction!.TransactionId, out var result))
        {
            yield return "no result";
            yield break;
        }

        var flagged = result.Decision != "Allow";
        if (flagged != message.ExpectFlagged)
            yield return $"expected {Describe(message.ExpectFlagged)}, got {Describe(flagged)}";

        if (result.Alerts != (flagged ? 1 : 0))
            yield return $"decision {result.Decision} has {result.Alerts} alert(s)";

        if (!message.ExpectFlagged || !flagged)
            yield break;

        var expected = (message.ExpectedReasons ?? []).Order().ToList();
        var actual = result.Reasons.Select(r => r.Code).Order().ToList();
        if (!expected.SequenceEqual(actual))
            yield return $"expected reasons {string.Join(", ", expected)}, got {(actual.Count == 0 ? "none" : string.Join(", ", actual))}";

        if (result.Reasons.Any(r => string.IsNullOrWhiteSpace(r.Detail)))
            yield return "a reason has no description";
    }

    private static CaseResult CheckMalformed(
        Message message, Dictionary<string, DateTimeOffset> sentAt, Collected collected, List<string> failures)
    {
        var arrived = collected.DeadLettered.TryGetValue(message.MessageId, out var seenAt);
        if (!arrived)
            failures.Add($"{message.CaseName}: not found on the dead-letter queue");

        return new CaseResult(
            message.CaseName,
            "dead-lettered",
            arrived ? "dead-lettered" : "not dead-lettered",
            arrived,
            arrived ? Latency(sentAt, message.MessageId, seenAt) : null,
            null);
    }

    private static string Describe(bool flagged) => flagged ? "flagged" : "clean";

    private static long? Latency(Dictionary<string, DateTimeOffset> sentAt, string id, DateTimeOffset? seenAt) =>
        seenAt is { } seen && sentAt.TryGetValue(id, out var sent) ? (long)(seen - sent).TotalMilliseconds : null;
}
