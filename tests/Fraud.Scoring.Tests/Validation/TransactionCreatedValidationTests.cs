using System.Text.Json;
using Fraud.Contracts;
using Fraud.Contracts.Enums;
using Fraud.Scoring.Validation;

namespace Fraud.Scoring.Tests.Validation;

public class TransactionCreatedValidationTests
{
    private readonly TransactionCreatedValidation _validator = new();

    [Theory]
    [InlineData(Channel.Online)]
    [InlineData(Channel.CardPresent)]
    [InlineData(Channel.Atm)]
    public void A_complete_transaction_is_valid_on_every_channel(Channel channel) =>
        Assert.True(_validator.Validate(TestData.Tx() with { Channel = channel }).IsValid);

    [Fact]
    public void An_empty_payload_is_invalid() =>
        Assert.False(_validator.Validate(JsonSerializer.Deserialize<TransactionCreated>("{}")!).IsValid);
}
