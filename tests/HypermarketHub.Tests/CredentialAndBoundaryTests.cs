using BuildingBlocks.Core;
using BuildingBlocks.Validation;
using Identity.Application;
using Inventory.Application;
using Sales.Application;
using Xunit;

namespace HypermarketHub.Tests;

[Trait("Category", "Unit")]
public sealed class CredentialAndBoundaryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-email")]
    [InlineData("Display <x@example.test>")]
    public void Email_rejects_invalid_or_display_address(string? email) => Assert.Throws<RuleException>(() => Credentials.Email(email));
    [Fact]
    public void Email_normalizes_case_and_whitespace() => Assert.Equal("person@example.test", Credentials.Email(" Person@EXAMPLE.test "));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("UPPERCASE!12345")]
    [InlineData("lowercase!12345")]
    [InlineData("UpperLower!MissingDigits")]
    [InlineData("UpperLower123456")]
    public void Password_enforces_each_composition_requirement(string? password) => Assert.Throws<RuleException>(() => Credentials.Password(password));

    [Fact]
    public void Password_length_boundaries_are_explicit()
    {
        Credentials.Password("Aa1!" + new string('x', 8));
        Credentials.Password("Aa1!" + new string('x', 124));
        Assert.Throws<RuleException>(() => Credentials.Password("Aa1!" + new string('x', 125)));
    }

    [Fact]
    public void Missing_request_is_a_validation_error()
        => Assert.Throws<InputValidationException>(() => InputValidation.Ensure(new ProductInputValidator(), null!));

    [Theory]
    [InlineData("!!!!!!!!!!!!")]
    [InlineData("AAAAAAAAAAAA")]
    [InlineData("AAAA")]
    public void Version_must_decode_to_exactly_eight_bytes(string version)
        => Assert.False(new ProductEditValidator().Validate(new ProductEdit("Milk", "Dairy", 1, true, version)).IsValid);

    [Fact]
    public void Validators_accept_valid_edit_login_and_registration()
    {
        Assert.True(new ProductEditValidator().Validate(new ProductEdit("Milk", "Dairy", 1, true, Convert.ToBase64String(new byte[8]))).IsValid);
        Assert.True(new LoginInputValidator().Validate(new LoginInput("x@example.test", "password")).IsValid);
        Assert.True(new RegisterInputValidator().Validate(new RegisterInput("x@example.test", "Example!Password923", "Person")).IsValid);
    }

    [Fact]
    public void Text_and_collection_limits_reject_oversized_inputs()
    {
        Assert.False(new ProductInputValidator().Validate(new ProductInput(new string('x', 33), "Milk", "Dairy", 1)).IsValid);
        Assert.False(new StockInputValidator().Validate(new StockInput(0, new string('x', 241), Convert.ToBase64String(new byte[8]))).IsValid);
        Assert.False(new CheckoutInputValidator().Validate(new CheckoutInput(Enumerable.Range(0, 51).Select(_ => new CartItem(Guid.NewGuid(), 1)).ToList(), 100)).IsValid);
        Assert.False(new ReserveRequestValidator().Validate(new ReserveRequest([])).IsValid);
        Assert.False(new LoginInputValidator().Validate(new LoginInput("x@example.test", new string('x', 129))).IsValid);
    }
}
