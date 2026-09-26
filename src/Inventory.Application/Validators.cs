using FluentValidation;
namespace Inventory.Application;

public sealed class ProductInputValidator : AbstractValidator<ProductInput>
{
    public ProductInputValidator()
    {
        RuleFor(x => x.Barcode).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Category).NotEmpty().MaximumLength(80);
        RuleFor(x => x.Price).GreaterThan(0).LessThanOrEqualTo(1_000_000).PrecisionScale(18, 2, true);
    }
}
public sealed class ProductEditValidator : AbstractValidator<ProductEdit>
{
    public ProductEditValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Category).NotEmpty().MaximumLength(80);
        RuleFor(x => x.Price).GreaterThan(0).LessThanOrEqualTo(1_000_000).PrecisionScale(18, 2, true);
        RuleFor(x => x.Version).Must(VersionRules.IsRowVersion).WithMessage("Version must be an eight-byte base64 rowversion.");
    }
}
public sealed class StockInputValidator : AbstractValidator<StockInput>
{
    public StockInputValidator()
    {
        RuleFor(x => x.Delta).NotEqual(0).InclusiveBetween(-10_000_000, 10_000_000);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(240);
        RuleFor(x => x.Version).Must(VersionRules.IsRowVersion).WithMessage("Version must be an eight-byte base64 rowversion.");
    }
}
public sealed class ReserveItemValidator : AbstractValidator<ReserveItem>
{
    public ReserveItemValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.Quantity).InclusiveBetween(1, 1000);
    }
}
public sealed class ReserveRequestValidator : AbstractValidator<ReserveRequest>
{
    public ReserveRequestValidator()
    {
        RuleFor(x => x.Items).NotNull().Must(x => x is not null && x.Count is >= 1 and <= 50).WithMessage("A cart must contain 1 to 50 items.");
        RuleForEach(x => x.Items).NotNull().SetValidator(new ReserveItemValidator());
        RuleFor(x => x.Items).Must(items => items is null || items.Where(x => x is not null).Select(x => x.ProductId).Distinct().Count() == items.Count)
            .WithMessage("Cart items must be non-null and products must be unique.");
    }
}
internal static class VersionRules
{
    public static bool IsRowVersion(string? value)
    {
        if (value is null || value.Length != 12)
            return false;
        Span<byte> bytes = stackalloc byte[8];
        return Convert.TryFromBase64String(value, bytes, out var count) && count == 8;
    }
}
