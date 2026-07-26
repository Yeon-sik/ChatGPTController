namespace YeonsikPresence.Validation;

public sealed record ValidationResult(bool IsValid, string? ErrorMessage, IReadOnlyList<string> Warnings)
{
    public static ValidationResult Success(IReadOnlyList<string> warnings) => new(true, null, warnings);
    public static ValidationResult Failure(string error) => new(false, error, Array.Empty<string>());
}
