using System.ComponentModel.DataAnnotations;

namespace RentCare.Application.Common;

/// <summary>
/// Base exception for expected, user-facing failures raised by services.
/// The API maps these to RFC 7807 problem details; the HTTP client maps them back.
/// </summary>
public class RentCareException(string message, string code = "error", int statusCode = 400) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public sealed class NotFoundException(string entity, object key)
    : RentCareException($"{entity} '{key}' was not found.", "not_found", 404);

public sealed class ForbiddenException(string message = "You do not have permission to perform this action.")
    : RentCareException(message, "forbidden", 403);

public sealed class UnauthenticatedException(string message = "Please sign in to continue.")
    : RentCareException(message, "unauthenticated", 401);

public sealed class ValidationFailedException(IReadOnlyDictionary<string, string[]> errors)
    : RentCareException("One or more fields are invalid.", "validation_failed", 422)
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;

    public override string Message =>
        Errors.Count == 0 ? base.Message : string.Join(" ", Errors.SelectMany(e => e.Value));
}

/// <summary>Server-side enforcement of the same DataAnnotations rules the Blazor forms use.</summary>
public static class ModelValidator
{
    public static void EnsureValid(object model)
    {
        var results = new List<ValidationResult>();
        if (Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true))
            return;

        var errors = results
            .SelectMany(r => (r.MemberNames.Any() ? r.MemberNames : [""]).Select(m => (Member: m, r.ErrorMessage)))
            .GroupBy(x => x.Member)
            .ToDictionary(g => g.Key, g => g.Select(x => x.ErrorMessage ?? "Invalid value.").ToArray());
        throw new ValidationFailedException(errors);
    }
}

/// <summary>Rejects dates earlier than today. Null is allowed (use [Required] to forbid it).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class NotInPastAttribute : ValidationAttribute
{
    public NotInPastAttribute() : base("The date cannot be in the past.") { }

    public override bool IsValid(object? value) => value switch
    {
        null => true,
        DateOnly d => d >= DateOnly.FromDateTime(DateTime.Today),
        DateTime dt => dt.Date >= DateTime.Today,
        DateTimeOffset dto => dto.LocalDateTime.Date >= DateTime.Today,
        _ => false
    };
}

/// <summary>Requires a boolean to be true (e.g. accepting the terms of use).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MustBeTrueAttribute : ValidationAttribute
{
    public MustBeTrueAttribute() : base("This must be accepted.") { }
    public override bool IsValid(object? value) => value is true;
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize)
{
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
    public bool HasNext => Page < TotalPages;
    public bool HasPrevious => Page > 1;
}
