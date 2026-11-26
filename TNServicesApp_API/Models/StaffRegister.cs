using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Models
{
    public class StaffRegister
    {
        [Required]
        public string phone { get; set; }
        [Required]
        public string password { get; set; }
        [Required]
        public int roleId { get; set; }
        [Required]
        public string name { get; set; }
        [Required]
        public string area { get; set; }
        [Required]
        public string district { get; set; }
        [Required]
        public string pincode { get; set; }
        [Required]
        public string email { get; set; }
        [Required]
        public string role { get; set; }
        [Required]
        public int isActive { get; set; }
        [Required]
        public string gender { get; set; }
    }

    public class LoginRequest
    {
        [Required]
        public string username { get; set; } = string.Empty;
        [Required]
        public string password { get; set; } = string.Empty;
    }

    public class LoginSuccessResponse
    {
        public string Message { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string ExpiresAt { get; set; } = string.Empty;
        public string Token { get; set; } = string.Empty; // 👈 Add this to pass JWT to Controller
    }
}
