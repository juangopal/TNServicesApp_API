using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Domains.Education.Models;

/// <summary>SSLC (Class 10) student result. Property names match the stored procedure JSON.</summary>
public class StudentsInsertRequest : IValidatableObject
{
    [Range(1, int.MaxValue)] public int RegisterId { get; set; }
    [Range(0, 1000)] public int Total { get; set; }
    [Required, StringLength(200, MinimumLength = 2)] public string Name { get; set; } = string.Empty;
    [Required, StringLength(25)] public string Medium { get; set; } = string.Empty;
    public DateOnly DateOfBirth { get; set; }
    [Required, StringLength(10)] public string Gender { get; set; } = string.Empty;
    [Required, RegularExpression("^[6-9][0-9]{9}$", ErrorMessage = "Enter a valid 10-digit mobile number.")] public string Phone { get; set; } = string.Empty;
    [Required, StringLength(300)] public string School { get; set; } = string.Empty;
    [Required, StringLength(200)] public string Area { get; set; } = string.Empty;
    [Required, StringLength(100)] public string District { get; set; } = string.Empty;
    [Required, RegularExpression("^6[0-4][0-9]{4}$", ErrorMessage = "Enter a valid Tamil Nadu pincode.")] public string Pincode { get; set; } = string.Empty;
    [Range(1, 255)] public int SchoolType { get; set; }
    [Required, MinLength(1), MaxLength(12)] public List<SubjectMark> Marks { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (DateOfBirth > today.AddYears(-10) || DateOfBirth < today.AddYears(-30))
            yield return new ValidationResult("Date of birth is not plausible for a student.", [nameof(DateOfBirth)]);

        var seen = new HashSet<int>();
        foreach (var m in Marks)
            if (!seen.Add(m.Code))
                yield return new ValidationResult("Each subject can appear only once.", [nameof(Marks)]);

        if (Marks.Sum(m => m.Mark) != Total)
            yield return new ValidationResult("Total must equal the sum of the subject marks.", [nameof(Total)]);
    }
}

public sealed class SubjectMark
{
    [Range(1, 255)] public int Code { get; set; }
    [Range(0, 100)] public int Mark { get; set; }
}

/// <summary>HSC (Class 12) student result.</summary>
public sealed class HscInsertRequest : StudentsInsertRequest
{
    [Range(1, 255)] public int GroupId { get; set; }
}
