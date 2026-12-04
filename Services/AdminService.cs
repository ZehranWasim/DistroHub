using DistroHub.Data;
using DistroHub.Models;

namespace DistroHub.Services;

public class AdminStats
{
    public int PendingDistributors { get; set; }
    public int ActiveDistributors { get; set; }
    public int Shopkeepers { get; set; }
    public int Categories { get; set; }
    public int Products { get; set; }
    public int Orders { get; set; }
}

public class AdminService
{
    private readonly DbHelper _db;

    public AdminService(DbHelper db) => _db = db;

    public async Task<AdminStats> GetStatsAsync()
    {
        var stats = await _db.QuerySingleAsync(
            @"SELECT
                (SELECT COUNT(*) FROM Users WHERE Role = 'Distributor' AND IsApproved = 0 AND IsActive = 1) AS Pending,
                (SELECT COUNT(*) FROM Users WHERE Role = 'Distributor' AND IsApproved = 1 AND IsActive = 1) AS ActiveDist,
                (SELECT COUNT(*) FROM Users WHERE Role = 'Shopkeeper' AND IsActive = 1) AS Shops,
                (SELECT COUNT(*) FROM Categories) AS Cats,
                (SELECT COUNT(*) FROM Products WHERE IsActive = 1) AS Prods,
                (SELECT COUNT(*) FROM Orders) AS Ords",
            r => new AdminStats
            {
                PendingDistributors = r.Get<int>("Pending"),
                ActiveDistributors = r.Get<int>("ActiveDist"),
                Shopkeepers = r.Get<int>("Shops"),
                Categories = r.Get<int>("Cats"),
                Products = r.Get<int>("Prods"),
                Orders = r.Get<int>("Ords")
            });
        return stats ?? new AdminStats();
    }

    // Unapproved ones first, then newest first
    public Task<List<User>> GetDistributorsAsync() =>
        _db.QueryAsync(
            @"SELECT Id, FullName, Email, BusinessName, Phone, City, IsApproved, IsActive, CreatedAt
              FROM Users
              WHERE Role = 'Distributor'
              ORDER BY IsApproved ASC, CreatedAt DESC",
            r => new User
            {
                Id = r.Get<int>("Id"),
                FullName = r.Get<string>("FullName"),
                Email = r.Get<string>("Email"),
                BusinessName = r.Get<string?>("BusinessName"),
                Phone = r.Get<string?>("Phone"),
                City = r.Get<string?>("City"),
                IsApproved = r.Get<bool>("IsApproved"),
                IsActive = r.Get<bool>("IsActive"),
                CreatedAt = r.Get<DateTime>("CreatedAt")
            });

    public Task<int> ApproveDistributorAsync(int id) =>
        _db.ExecuteAsync(
            "UPDATE Users SET IsApproved = 1, IsActive = 1 WHERE Id = @Id AND Role = 'Distributor'",
            new[] { DbHelper.Param("@Id", id) });

    // Used for Reject, Deactivate and Reactivate
    public Task<int> SetDistributorActiveAsync(int id, bool active) =>
        _db.ExecuteAsync(
            "UPDATE Users SET IsActive = @Active WHERE Id = @Id AND Role = 'Distributor'",
            new[] { DbHelper.Param("@Id", id), DbHelper.Param("@Active", active) });
}