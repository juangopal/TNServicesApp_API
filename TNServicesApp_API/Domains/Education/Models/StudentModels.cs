using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Domains.Education.Models;

/// <summary>SSLC (Class 10) student result. Property names match the stored procedure JSON.</summary>
public class StudentsInsertRequest : IValidatableObject
{
    [Range(1, int.MaxValue, ErrorMessage = "Enter the register number.")] public int RegisterId { get; set; }
    [Range(0, 1000, ErrorMessage = "The total must be between 0 and 1000.")] public int Total { get; set; }
    [Required(ErrorMessage = "Enter the student's name."), StringLength(200, MinimumLength = 2, ErrorMessage = "The name must have 2 to 200 letters.")] public string Name { get; set; } = string.Empty;
    [Required(ErrorMessage = "Choose the medium."), StringLength(25, ErrorMessage = "The medium is too long.")] public string Medium { get; set; } = string.Empty;
    public DateOnly DateOfBirth { get; set; }
    [Required(ErrorMessage = "Choose the gender."), StringLength(10, ErrorMessage = "The gender is too long.")] public string Gender { get; set; } = string.Empty;
    [Required(ErrorMessage = "Enter the mobile number."), RegularExpression("^[6-9][0-9]{9}$", ErrorMessage = "Enter a valid 10-digit mobile number.")] public string Phone { get; set; } = string.Empty;
    [Required(ErrorMessage = "Enter the school."), StringLength(300, ErrorMessage = "The school name is too long.")] public string School { get; set; } = string.Empty;
    [Required(ErrorMessage = "Enter the area."), StringLength(200, ErrorMessage = "The area is too long.")] public string Area { get; set; } = string.Empty;
    [Required(ErrorMessage = "Choose the district."), StringLength(100, ErrorMessage = "The district is too long.")] public string District { get; set; } = string.Empty;
    [Required(ErrorMessage = "Enter the pincode."), RegularExpression("^6[0-4][0-9]{4}$", ErrorMessage = "Enter a valid Tamil Nadu pincode.")] public string Pincode { get; set; } = string.Empty;
    [Range(1, 255, ErrorMessage = "Choose the type of school.")] public int SchoolType { get; set; }
    [Required(ErrorMessage = "Enter the marks."), MinLength(1, ErrorMessage = "Enter the marks."), MaxLength(12, ErrorMessage = "There are too many subjects.")] public List<SubjectMark> Marks { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (DateOfBirth > today.AddYears(-10) || DateOfBirth < today.AddYears(-30))
            yield return new ValidationResult("Please check the date of birth: a student is 10 to 30 years old.", [nameof(DateOfBirth)]);

        var seen = new HashSet<int>();
        foreach (var m in Marks)
            if (!seen.Add(m.Code))
                yield return new ValidationResult("Each subject can appear only once.", [nameof(Marks)]);

        if (Marks.Sum(m => m.Mark) != Total)
            yield return new ValidationResult("The total is not the sum of the marks.", [nameof(Total)]);
    }
}

public sealed class SubjectMark
{
    [Range(1, 255, ErrorMessage = "Choose the subject.")] public int Code { get; set; }
    [Range(0, 100, ErrorMessage = "A mark must be between 0 and 100.")] public int Mark { get; set; }
}

/// <summary>HSC (Class 12) student result.</summary>
public sealed class HscInsertRequest : StudentsInsertRequest
{
    [Range(1, 255, ErrorMessage = "Choose the group.")] public int GroupId { get; set; }
}
