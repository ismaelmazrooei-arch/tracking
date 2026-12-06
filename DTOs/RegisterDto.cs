using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.DTOs;

public class RegisterDto
{
    [Required, StringLength(100, MinimumLength = 3)]
    public string Username { get; set; } = string.Empty;
    [Required, StringLength(100, MinimumLength = 12)]
    public string Password { get; set; } = string.Empty;
    [Required, StringLength(150)]
    public string FullName { get; set; } = string.Empty;
    [Required, Phone, StringLength(20)]
    public string PhoneNumber { get; set; } = string.Empty;
}

public class StaffRegisterDto : RegisterDto
{
    [Required]
    [RegularExpression("^(Admin|SalesManager|Supervisor|Visitor|Viewer)$")]
    public string Role { get; set; } = string.Empty;
}
