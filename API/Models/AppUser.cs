using Microsoft.AspNetCore.Identity;

namespace API.Models;

public class AppUser : IdentityUser
{
    public string? FullName { get; set; }

    /// <summary>Relative public path of the profile image (e.g. "/uploads/abc.png"), or null for the default avatar.</summary>
    public string? ProfileImage { get; set; }
}
