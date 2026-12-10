using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Inventria.Models;
using BCrypt.Net;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;

namespace Inventria.Controllers;

// Self-service editing of one's own account. Deliberately its own controller
// rather than a method on UsersController: that one is [Authorize(Roles =
// Admin)] at the class level, and an Employee editing their own name and email
// is not an admin action.
[Authorize]
[Route("api/users/me")]
[ApiController]
public class UserProfileController : ControllerBase
{
    private readonly InventriaDbContext _context;
    private readonly IWebHostEnvironment _environment;
    private readonly IConfiguration _configuration;
    private readonly LoginThrottle _throttle;

    public UserProfileController(InventriaDbContext context, IWebHostEnvironment environment, IConfiguration configuration, LoginThrottle throttle)
    {
        _throttle = throttle;
        _configuration = configuration;
        _context = context;
        _environment = environment;
    }

    // What the Settings page loads on mount. Login has never returned anything
    // beyond username and role, so without this, a page reload had no way to
    // know an account's email or notification preferences at all - the fields
    // this controller can save were never anywhere the frontend could read them
    // back from, "reset on reload" was really "never loaded".
    [HttpGet]
    public IActionResult GetMe()
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = _context.Users.Find(id);
        if (user == null) return NotFound(new { Message = "User not found." });

        return Ok(new
        {
            Username = user.Username,
            Email = user.Email,
            NotifyLowStock = user.NotifyLowStock,
            NotifyDailySummary = user.NotifyDailySummary,
            AvatarUrl = AvatarStorage.UrlFor(user.AvatarPath)
        });
    }

    [HttpPatch]
    public IActionResult UpdateMe([FromBody] UpdateMeRequest request)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = _context.Users.Find(id);
        if (user == null) return NotFound(new { Message = "User not found." });

        var username = request.Username.Trim();

        // Same duplicate check UsersController.UpdateUser makes - a username is
        // still unique account-wide even when someone is only editing their own.
        if (_context.Users.Any(u => u.Username == username && u.Id != id))
        {
            return BadRequest(new { Message = "Username already exists." });
        }

        user.Username = username;
        user.Email = request.Email?.Trim() ?? string.Empty;
        user.NotifyLowStock = request.NotifyLowStock;
        user.NotifyDailySummary = request.NotifyDailySummary;

        try
        {
            _context.SaveChanges();
        }
        catch (DbUpdateException ex) when (UniqueConstraint.WasViolated(ex))
        {
            return BadRequest(new { Message = "Username already exists." });
        }

        // The JWT's Name claim still carries the old username until the next
        // login - same staleness UsersController.UpdateUser already accepts for
        // an admin renaming someone else. Returning the fresh values lets the
        // caller update what it has cached (localStorage) without waiting on that.
        return Ok(new
        {
            Message = "Profile updated successfully.",
            Username = user.Username,
            Email = user.Email,
            NotifyLowStock = user.NotifyLowStock,
            NotifyDailySummary = user.NotifyDailySummary,
            AvatarUrl = AvatarStorage.UrlFor(user.AvatarPath)
        });
    }

    // Replaces the account's photo. A GUID filename and a signature sniffed from
    // the bytes themselves - see AvatarStorage - so nothing here ever trusts the
    // upload's claimed name or Content-Type.
    [HttpPost("avatar")]
    [RequestSizeLimit(AvatarStorage.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> UploadAvatar(IFormFile? file)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = _context.Users.Find(id);
        if (user == null) return NotFound(new { Message = "User not found." });

        if (file is null)
        {
            return BadRequest(new { Message = "Choose an image to upload." });
        }

        var (relativePath, error) = await AvatarStorage.SaveAsync(file, _environment, HttpContext.RequestAborted);
        if (error is not null)
        {
            return BadRequest(new { Message = error });
        }

        var previousPath = user.AvatarPath;
        user.AvatarPath = relativePath;

        try
        {
            _context.SaveChanges();
        }
        catch
        {
            // The row was never updated to point at this file, so nothing else
            // will ever reference or clean it up - remove it now rather than
            // leave it behind as dead weight on disk.
            AvatarStorage.Delete(relativePath, _environment);
            throw;
        }

        // Only once the new path is durably saved: deleting the old file first
        // would leave the row pointing at nothing if SaveChanges then failed.
        AvatarStorage.Delete(previousPath, _environment);

        return Ok(new { Message = "Photo updated successfully.", AvatarUrl = AvatarStorage.UrlFor(user.AvatarPath) });
    }

    [HttpDelete("avatar")]
    public IActionResult DeleteAvatar()
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = _context.Users.Find(id);
        if (user == null) return NotFound(new { Message = "User not found." });

        var previousPath = user.AvatarPath;
        user.AvatarPath = null;
        _context.SaveChanges();
        AvatarStorage.Delete(previousPath, _environment);

        return Ok(new { Message = "Photo removed.", AvatarUrl = (string?)null });
    }

    // Until now the only way to change a password was an Admin overwriting it
    // from the Users screen - which means the Admin chose it, so no password on
    // the system was actually private to the person using it. This is the other
    // path: the account holder changing their own.
    [HttpPost("password")]
    public IActionResult ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = _context.Users.Find(id);
        if (user == null) return NotFound(new { Message = "User not found." });

        // The one check this endpoint exists to enforce. Skipping it would let
        // whoever holds the session cookie - not necessarily the account's owner
        // - set a new password with no proof they knew the old one, turning a
        // stolen cookie into a permanent takeover instead of a session that
        // expires.
        if (_throttle.PasswordProblem(user, request.CurrentPassword) is { } problem)
        {
            return BadRequest(new { Message = problem });
        }

        user.Password = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        // Ends every other session (a stolen cookie included); this one is re-issued below.
        user.TokenVersion++;
        _context.SaveChanges();
        AuthCookie.SignIn(Response, _configuration, user);

        return Ok(new { Message = "Password changed successfully." });
    }
}

public class UpdateMeRequest
{
    [NotBlank(ErrorMessage = "Username is required.")]
    [StringLength(100, ErrorMessage = "Username cannot be longer than 100 characters.")]
    [RegularExpression(@"^\s*[A-Za-z0-9._-]+\s*$", ErrorMessage = "Username can only use letters, digits, dots, dashes and underscores.")]
    public string Username { get; set; } = string.Empty;

    // Optional: the account can be edited before an email is ever set.
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(255, ErrorMessage = "Email cannot be longer than 255 characters.")]
    public string? Email { get; set; }

    // The Settings page's two notification toggles. This endpoint replaces the
    // whole profile the way it already does for Username and Email, so these
    // are read the same way - whatever the caller currently has switched on -
    // rather than treated as an optional partial update.
    public bool NotifyLowStock { get; set; }
    public bool NotifyDailySummary { get; set; }
}

public class ChangePasswordRequest
{
    [NotBlank(ErrorMessage = "Current password is required.")]
    public string CurrentPassword { get; set; } = string.Empty;

    // Same cap UserRequest.Password documents: BCrypt hashes only the first 72
    // bytes, so anything longer is a password whose tail does not actually
    // protect the account.
    [NotBlank(ErrorMessage = "New password is required.")]
    [StringLength(72, MinimumLength = 8, ErrorMessage = "Password must be 8 to 72 characters.")]
    public string NewPassword { get; set; } = string.Empty;
}
