using DistroHub.Data;
using DistroHub.Models;
using Microsoft.Data.SqlClient;

namespace DistroHub.Services;

public class AuthService
{
    private readonly DbHelper _db;

    public AuthService(DbHelper db) => _db = db;

    private static User MapUser(SqlDataReader r) => new()
    {
        Id = r.Get<int>("Id"),
        FullName = r.Get<string>("FullName"),
        Email = r.Get<string>("Email"),
        PasswordHash = r.Get<string>("PasswordHash"),
        Role = r.Get<string>("Role"),
        BusinessName = r.Get<string?>("BusinessName"),
        Phone = r.Get<string?>("Phone"),
        City = r.Get<string?>("City"),
        Address = r.Get<string?>("Address"),
        IsApproved = r.Get<bool>("IsApproved"),
        IsActive = r.Get<bool>("IsActive"),
        CreatedAt = r.Get<DateTime>("CreatedAt")
    };

    public async Task<(bool Success, string Message)> RegisterAsync(RegisterModel m)
    {
        // Only these two roles can self-register. Admin is never created here.
        if (m.Role != "Shopkeeper" && m.Role != "Distributor")
            return (false, "Invalid role selected.");

        var email = m.Email.Trim().ToLower();

        var exists = await _db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM Users WHERE Email = @Email",
            new[] { DbHelper.Param("@Email", email) });
        if (exists > 0)
            return (false, "An account with this email already exists.");

        bool isDistributor = m.Role == "Distributor";
        var hash = BCrypt.Net.BCrypt.HashPassword(m.Password);

        await _db.ExecuteAsync(
            @"INSERT INTO Users (FullName, Email, PasswordHash, Role, BusinessName, Phone, City, Address, IsApproved)
              VALUES (@FullName, @Email, @Hash, @Role, @Business, @Phone, @City, @Address, @Approved)",
            new[]
            {
                DbHelper.Param("@FullName", m.FullName.Trim()),
                DbHelper.Param("@Email", email),
                DbHelper.Param("@Hash", hash),
                DbHelper.Param("@Role", m.Role),
                DbHelper.Param("@Business", m.BusinessName.Trim()),
                DbHelper.Param("@Phone", m.Phone.Trim()),
                DbHelper.Param("@City", m.City.Trim()),
                DbHelper.Param("@Address", string.IsNullOrWhiteSpace(m.Address) ? null : m.Address.Trim()),
                DbHelper.Param("@Approved", !isDistributor)   // shopkeepers auto-approved, distributors wait for admin
            });

        return (true, isDistributor
            ? "Registered! An admin must approve your account before you can log in."
            : "Registered! You can log in now.");
    }

    public async Task<(SessionUser? User, string Message)> LoginAsync(string email, string password)
    {
        var user = await _db.QuerySingleAsync(
            "SELECT * FROM Users WHERE Email = @Email",
            MapUser,
            new[] { DbHelper.Param("@Email", email.Trim().ToLower()) });

        // Same message for "no such user" and "wrong password" (don't reveal which)
        const string invalid = "Invalid email or password.";
        if (user == null) return (null, invalid);

        bool passwordOk;
        try { passwordOk = BCrypt.Net.BCrypt.Verify(password, user.PasswordHash); }
        catch { passwordOk = false; }   // e.g. placeholder hash that isn't valid BCrypt
        if (!passwordOk) return (null, invalid);

        if (!user.IsActive) return (null, "This account has been deactivated.");
        if (!user.IsApproved) return (null, "Your account is waiting for admin approval.");

        return (new SessionUser
        {
            Id = user.Id,
            FullName = user.FullName,
            Email = user.Email,
            Role = user.Role,
            BusinessName = user.BusinessName
        }, string.Empty);
    }

    // Dev helper: gives the seed users from Phase 1 a real password ("Password123")
    public async Task FixSeedPasswordsAsync()
    {
        var hash = BCrypt.Net.BCrypt.HashPassword("Password123");
        await _db.ExecuteAsync(
            "UPDATE Users SET PasswordHash = @Hash WHERE PasswordHash = 'CHANGE_ME'",
            new[] { DbHelper.Param("@Hash", hash) });
    }
}