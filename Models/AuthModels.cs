using System.ComponentModel.DataAnnotations;

namespace DistroHub.Models;

// What we keep in the browser session after login (never the password)
public class SessionUser
{
    public int Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string? BusinessName { get; set; }
}

public class LoginModel
{
    [Required(ErrorMessage = "Email is required")]
    [EmailAddress(ErrorMessage = "Enter a valid email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required")]
    public string Password { get; set; } = string.Empty;
}

public class RegisterModel
{
    [Required(ErrorMessage = "Please choose a role")]
    public string Role { get; set; } = string.Empty;

    [Required(ErrorMessage = "Full name is required")]
    [StringLength(100)]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Shop / company name is required")]
    [StringLength(150)]
    public string BusinessName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required")]
    [EmailAddress(ErrorMessage = "Enter a valid email")]
    [StringLength(150)]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Phone is required")]
    [RegularExpression(@"^03\d{2}-?\d{7}$", ErrorMessage = "Use format 03XX-XXXXXXX")]
    public string Phone { get; set; } = string.Empty;

    [Required(ErrorMessage = "City is required")]
    [StringLength(60)]
    public string City { get; set; } = string.Empty;

    [StringLength(250)]
    public string? Address { get; set; }

    [Required(ErrorMessage = "Password is required")]
    [MinLength(6, ErrorMessage = "Password must be at least 6 characters")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please confirm your password")]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public static class RoleHelper
{
    // Where each role lands after login
    public static string HomeFor(string? role) => role switch
    {
        "Admin" => "/admin",
        "Distributor" => "/distributor",
        _ => "/shop"
    };
}