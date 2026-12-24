using System.ComponentModel.DataAnnotations;

namespace Web.Models.Auth;

public class LoginViewModel
{
    [Required(ErrorMessage = "Username is required")]
    [Display(Name = "Username")]
    public string Username { get; set; } = string.Empty;

    [Required(ErrorMessage = "PIN is required")]
    [RegularExpression(@"^\d{4}$", ErrorMessage = "PIN must be exactly 4 digits")]
    [DataType(DataType.Password)]
    [Display(Name = "PIN")]
    public string Pin { get; set; } = string.Empty;

    [Display(Name = "Remember me")]
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }

    /// <summary>The active accounts offered on the sign-in screen's name picker.</summary>
    public List<SignInUserViewModel> Users { get; set; } = new();
}

/// <summary>What the (unauthenticated) sign-in screen is allowed to know about a user: a name to pick.</summary>
public record SignInUserViewModel(string Username, string DisplayName, string Initials);
