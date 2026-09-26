using BuildingBlocks.Validation;
using Inventory.Application;
using Sales.Application;
using Identity.Application;
using Xunit;
namespace HypermarketHub.Tests;

[Trait("Category", "Validation")]
public sealed class ValidationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Product_names_cannot_be_missing(string? name)
    {
        var result = new ProductInputValidator().Validate(new ProductInput("123", name!, "Dairy", 55));
        Assert.Contains(result.Errors, x => x.PropertyName == "Name");
    }
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(0.001)]
    [InlineData(1000001)]
    public void Product_price_boundaries_are_enforced(decimal price) => Assert.False(new ProductInputValidator().Validate(new ProductInput("123", "Milk", "Dairy", price)).IsValid);
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1001)]
    public void Checkout_quantity_boundaries_are_enforced(int quantity) => Assert.False(new CheckoutInputValidator().Validate(new CheckoutInput([new(Guid.NewGuid(), quantity)], 100)).IsValid);
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("bad-base64")]
    public void Stock_requires_valid_rowversion(string? version) => Assert.False(new StockInputValidator().Validate(new StockInput(1, "Receipt", version!)).IsValid);
    [Fact]
    public void Null_nested_items_produce_validation_failure_not_null_reference()
    {
        Assert.False(new CheckoutInputValidator().Validate(new CheckoutInput([null!], 100)).IsValid);
        Assert.False(new ReserveRequestValidator().Validate(new ReserveRequest([null!])).IsValid);
    }
    [Fact]
    public void Null_carts_are_rejected() => Assert.False(new CheckoutInputValidator().Validate(new CheckoutInput(null!, 100)).IsValid);
    [Fact]
    public void Duplicate_items_are_rejected()
    {
        var id = Guid.NewGuid();
        Assert.False(new CheckoutInputValidator().Validate(new CheckoutInput([new(id, 1), new(id, 1)], 100)).IsValid);
    }
    [Fact]
    public void Validation_reports_multiple_fields()
    {
        var ex = Assert.Throws<InputValidationException>(() => InputValidation.Ensure(new ProductInputValidator(), new ProductInput("", "", "", 0)));
        Assert.Contains("Name", ex.Errors.Keys);
        Assert.Contains("Price", ex.Errors.Keys);
    }
    [Theory]
    [InlineData("bad-email")]
    [InlineData(null)]
    [InlineData("")]
    public void Registration_requires_an_email(string? email) => Assert.False(new RegisterInputValidator().Validate(new RegisterInput(email!, "Example!Password923", "Name")).IsValid);
}

