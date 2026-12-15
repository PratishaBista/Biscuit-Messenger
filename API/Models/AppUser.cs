using Microsoft.AspNetCore.Identity;

namespace API.Models;

public class AppUser : IdentityUser
{
    /// <summary>Relative public path of the profile image (e.g. "/uploads/abc.png"), or null for the default avatar.</summary>
    public string? ProfileImage { get; set; }

    /// <summary>Route this user's calls through the TURN relay, so the other person never sees their IP address.</summary>
    public bool HideIpInCalls { get; set; }

    /// <summary>Off: looks offline to everyone, and can't see who else is online either.</summary>
    public bool ShowOnlineStatus { get; set; } = true;

    /// <summary>Off: nobody learns that this user read their messages, and this user gets no receipts either.</summary>
    public bool SendReadReceipts { get; set; } = true;
}
