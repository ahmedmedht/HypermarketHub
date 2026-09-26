using FluentValidation;
namespace BuildingBlocks.Validation;

public sealed class InputValidationException(Dictionary<string, string[]> errors) : Exception("One or more input fields are invalid.")
{
    public Dictionary<string, string[]> Errors { get; } = errors;
}

public static class InputValidation
{
    public static void Ensure<T>(IValidator<T> validator, T value)
    {
        if (value is null)
            throw new InputValidationException(new() { ["body"] = ["A request body is required."] });
        var result = validator.Validate(value);
        if (!result.IsValid)
            throw new InputValidationException(result.Errors.GroupBy(x => x.PropertyName)
                .ToDictionary(x => x.Key, x => x.Select(e => e.ErrorMessage).Distinct().ToArray()));
    }
}
