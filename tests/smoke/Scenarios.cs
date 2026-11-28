using Fraud.Contracts;
using Fraud.Contracts.Enums;

namespace Smoke;

/// <summary>One message to send. <see cref="Transaction"/> is null for the malformed message.</summary>
public sealed record Message(
    string CaseName,
    string MessageId,
    TransactionCreated? Transaction,
    bool ExpectFlagged = false,
    string[]? ExpectedReasons = null);

public static class Scenarios
{
    public const string Duplicate = "duplicate-message";
    public const string Malformed = "malformed-message";

    // The rules in src/Fraud.Scoring/appsettings.json these cases are built around:
    // review at 40 points; velocity > 5 in 10 min = 40; amount > 5x average after 5 transactions = 30;
    // another country within 1 hour = 40. An amount spike alone (30) is therefore not flagged,
    // so large-amount also changes country and expects both reasons.
    private const string AmountSpike = "AMOUNT_SPIKE";
    private const string ImpossibleTravel = "IMPOSSIBLE_TRAVEL";
    private const string VelocityHigh = "VELOCITY_HIGH";

    /// <summary>
    /// The messages in send order. Customer ids are new on every run, so earlier runs and the
    /// simulator can't affect the scoring state.
    /// </summary>
    public static IReadOnlyList<Message> Build(DateTimeOffset now)
    {
        var messages = new List<Message>();

        for (var i = 1; i <= 3; i++)
            messages.Add(Clean($"clean-normal-{i}", NewTransaction(Guid.NewGuid(), 100m + i, now)));

        var spender = Guid.NewGuid();
        var merchant = Guid.NewGuid();
        foreach (var minutesAgo in new[] { 50, 40, 30, 20, 5 })
            messages.Add(Clean("large-amount", NewTransaction(spender, 100m, now.AddMinutes(-minutesAgo), merchant: merchant)));
        messages.Add(Flagged("large-amount", NewTransaction(spender, 5000m, now, "US", merchant), AmountSpike, ImpossibleTravel));

        var burster = Guid.NewGuid();
        var shop = Guid.NewGuid();
        for (var secondsAgo = 50; secondsAgo >= 10; secondsAgo -= 10)
            messages.Add(Clean("burst", NewTransaction(burster, 100m, now.AddSeconds(-secondsAgo), merchant: shop)));
        messages.Add(Flagged("burst", NewTransaction(burster, 100m, now, merchant: shop), VelocityHigh));

        var traveller = Guid.NewGuid();
        messages.Add(Clean("unusual-location", NewTransaction(traveller, 100m, now.AddMinutes(-10))));
        messages.Add(Flagged("unusual-location", NewTransaction(traveller, 100m, now, "US"), ImpossibleTravel));

        var repeater = Guid.NewGuid();
        messages.Add(Clean(Duplicate, NewTransaction(repeater, 100m, now.AddMinutes(-10))));
        var twice = Flagged(Duplicate, NewTransaction(repeater, 100m, now, "US"), ImpossibleTravel);
        messages.Add(twice);
        messages.Add(twice);

        messages.Add(new Message(Malformed, Guid.CreateVersion7().ToString(), Transaction: null));

        // Everything from here on is sent after the malformed message, which shows the processor kept going.
        var late = Guid.NewGuid();
        messages.Add(Clean("late-or-out-of-order", NewTransaction(late, 100m, now)));
        messages.Add(Clean("late-or-out-of-order", NewTransaction(late, 100m, now.AddMinutes(-30))));

        for (var i = 4; i <= 5; i++)
            messages.Add(Clean($"clean-normal-{i}", NewTransaction(Guid.NewGuid(), 100m + i, now)));

        return messages;
    }

    private static Message Clean(string name, TransactionCreated tx) =>
        new(name, tx.TransactionId.ToString(), tx);

    private static Message Flagged(string name, TransactionCreated tx, params string[] reasons) =>
        new(name, tx.TransactionId.ToString(), tx, ExpectFlagged: true, reasons);

    private static TransactionCreated NewTransaction(
        Guid customer, decimal amount, DateTimeOffset occurredAt, string country = "DK", Guid? merchant = null) =>
        new(TransactionId: Guid.CreateVersion7(),
            CustomerId: customer,
            MerchantId: merchant ?? Guid.NewGuid(),
            MerchantCategory: "grocery",
            Amount: amount,
            Currency: "DKK",
            Country: country,
            Channel: Channel.CardPresent,
            OccurredAt: occurredAt);
}
