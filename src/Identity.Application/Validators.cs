using FluentValidation;
namespace Identity.Application;

public sealed class RegisterInputValidator : AbstractValidator<RegisterInput>
{
    public RegisterInputValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254).EmailAddress();
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Password).NotEmpty().Length(12, 128)
            .Must(x => x is not null && x.Any(char.IsUpper) && x.Any(char.IsLower) && x.Any(char.IsDigit) && x.Any(c => !char.IsLetterOrDigit(c)))
            .WithMessage("Use upper case, lower case, a digit and a symbol.");
    }
}
public sealed class LoginInputValidator : AbstractValidator<LoginInput>
{
    public LoginInputValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254).EmailAddress();
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
    }
}
