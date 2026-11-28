using FluentValidation;
using Fraud.Contracts;

namespace Fraud.Scoring.Validation
{
    public class TransactionCreatedValidation : AbstractValidator<TransactionCreated>
    {
        public TransactionCreatedValidation()
        {
            RuleFor(x => x.TransactionId).NotEmpty()
                                         .WithMessage("TransactionId is required.");

            RuleFor(x => x.CustomerId).NotEmpty()
                                      .WithMessage("CustomerId is required.");

            RuleFor(x => x.Amount).GreaterThan(0)
                                  .WithMessage("Amount must be greater than zero.");

            RuleFor(x => x.Currency).NotEmpty()
                                    .Length(3)
                                    .WithMessage("Currency is required.");

            RuleFor(x => x.OccurredAt).NotEmpty()
                                      .Equal(x => default)
                                      .WithMessage("OccurredAt is required.");

            RuleFor(x => x.MerchantId).NotEmpty()
                                      .WithMessage("MerchantId is required.");

            RuleFor(x => x.Channel).NotEmpty()
                                   .IsInEnum()
                                   .WithMessage("Channel is required.");

            RuleFor(x => x.Country).NotEmpty()
                                   .Length(2)
                                   .WithMessage("Location is required.");

            RuleFor(x => x.MerchantCategory).NotEmpty()
                                            .WithMessage("MerchantCategory is required.");

            RuleFor(x => x.SchemaVersion).NotEmpty()
                                         .WithMessage("SchemaVersion is required.");
        }
    }
}
