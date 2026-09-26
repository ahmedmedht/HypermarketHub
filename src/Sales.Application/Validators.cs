using FluentValidation;
namespace Sales.Application;

public sealed class CartItemValidator : AbstractValidator<CartItem>
{
    public CartItemValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.Quantity).InclusiveBetween(1, 1000);
    }
}
public sealed class CheckoutInputValidator : AbstractValidator<CheckoutInput>
{
    public CheckoutInputValidator()
    {
        RuleFor(x => x.Items).NotNull().Must(x => x is not null && x.Count is >= 1 and <= 50).WithMessage("A cart must contain 1 to 50 items.");
        RuleForEach(x => x.Items).NotNull().SetValidator(new CartItemValidator());
        RuleFor(x => x.Items).Must(x => x is null || x.Where(i => i is not null).Select(i => i.ProductId).Distinct().Count() == x.Count)
            .WithMessage("Cart items must be non-null and products must be unique.");
        RuleFor(x => x.MaximumTotal).GreaterThan(0).LessThanOrEqualTo(50_000_000_000m).PrecisionScale(18, 2, true);
    }
}
