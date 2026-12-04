using DistroHub.Data;
using DistroHub.Models;
using Microsoft.Data.SqlClient;

namespace DistroHub.Services;

public class CategoryWithCount
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int ProductCount { get; set; }
}

public class CatalogService
{
    private readonly DbHelper _db;

    public CatalogService(DbHelper db) => _db = db;

    // ---------------- Categories ----------------

    public Task<List<Category>> GetCategoriesAsync() =>
        _db.QueryAsync("SELECT Id, Name FROM Categories ORDER BY Name",
            r => new Category { Id = r.Get<int>("Id"), Name = r.Get<string>("Name") });

    public Task<List<CategoryWithCount>> GetCategoriesWithCountAsync() =>
        _db.QueryAsync(
            @"SELECT c.Id, c.Name, COUNT(p.Id) AS ProductCount
              FROM Categories c
              LEFT JOIN Products p ON p.CategoryId = c.Id
              GROUP BY c.Id, c.Name
              ORDER BY c.Name",
            r => new CategoryWithCount
            {
                Id = r.Get<int>("Id"),
                Name = r.Get<string>("Name"),
                ProductCount = r.Get<int>("ProductCount")
            });

    // id = 0 means add, otherwise update
    public async Task<(bool Success, string Message)> SaveCategoryAsync(int id, string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return (false, "Category name is required.");
        if (name.Length > 80) return (false, "Category name is too long (max 80 characters).");

        var duplicates = await _db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM Categories WHERE Name = @Name AND Id <> @Id",
            new[] { DbHelper.Param("@Name", name), DbHelper.Param("@Id", id) });
        if (duplicates > 0) return (false, "A category with this name already exists.");

        if (id == 0)
            await _db.ExecuteAsync("INSERT INTO Categories (Name) VALUES (@Name)",
                new[] { DbHelper.Param("@Name", name) });
        else
            await _db.ExecuteAsync("UPDATE Categories SET Name = @Name WHERE Id = @Id",
                new[] { DbHelper.Param("@Name", name), DbHelper.Param("@Id", id) });

        return (true, id == 0 ? "Category added." : "Category updated.");
    }

    public async Task<(bool Success, string Message)> DeleteCategoryAsync(int id)
    {
        var used = await _db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM Products WHERE CategoryId = @Id",
            new[] { DbHelper.Param("@Id", id) });
        if (used > 0) return (false, "Can't delete: this category still has products.");

        await _db.ExecuteAsync("DELETE FROM Categories WHERE Id = @Id",
            new[] { DbHelper.Param("@Id", id) });
        return (true, "Category deleted.");
    }

    // ---------------- Products ----------------

    private static Product MapProduct(SqlDataReader r) => new()
    {
        Id = r.Get<int>("Id"),
        Name = r.Get<string>("Name"),
        Brand = r.Get<string>("Brand"),
        CategoryId = r.Get<int>("CategoryId"),
        CategoryName = r.Get<string?>("CategoryName"),
        UnitType = r.Get<string>("UnitType"),
        PackSize = r.Get<string?>("PackSize"),
        IsActive = r.Get<bool>("IsActive")
    };

    public Task<List<Product>> GetProductsAsync() =>
        _db.QueryAsync(
            @"SELECT p.Id, p.Name, p.Brand, p.CategoryId, c.Name AS CategoryName,
                     p.UnitType, p.PackSize, p.IsActive
              FROM Products p
              JOIN Categories c ON c.Id = p.CategoryId
              ORDER BY p.Name",
            MapProduct);

    // p.Id = 0 means add, otherwise update
    public async Task<(bool Success, string Message)> SaveProductAsync(Product p)
    {
        var name = p.Name?.Trim();
        var brand = p.Brand?.Trim();
        var unit = p.UnitType?.Trim();
        var pack = string.IsNullOrWhiteSpace(p.PackSize) ? null : p.PackSize.Trim();

        if (string.IsNullOrEmpty(name)) return (false, "Product name is required.");
        if (string.IsNullOrEmpty(brand)) return (false, "Brand is required.");
        if (p.CategoryId <= 0) return (false, "Please choose a category.");
        if (string.IsNullOrEmpty(unit)) return (false, "Unit type is required.");

        SqlParameter[] ps =
        {
            DbHelper.Param("@Id", p.Id),
            DbHelper.Param("@Name", name),
            DbHelper.Param("@Brand", brand),
            DbHelper.Param("@CategoryId", p.CategoryId),
            DbHelper.Param("@UnitType", unit),
            DbHelper.Param("@PackSize", pack)
        };

        var duplicates = await _db.ScalarAsync<int>(
            @"SELECT COUNT(*) FROM Products
              WHERE Brand = @Brand AND Name = @Name
                AND ISNULL(PackSize, '') = ISNULL(@PackSize, '') AND Id <> @Id", ps);
        if (duplicates > 0) return (false, "This product (same brand, name and pack size) already exists.");

        if (p.Id == 0)
            await _db.ExecuteAsync(
                @"INSERT INTO Products (Name, Brand, CategoryId, UnitType, PackSize)
                  VALUES (@Name, @Brand, @CategoryId, @UnitType, @PackSize)", ps);
        else
            await _db.ExecuteAsync(
                @"UPDATE Products
                  SET Name = @Name, Brand = @Brand, CategoryId = @CategoryId,
                      UnitType = @UnitType, PackSize = @PackSize
                  WHERE Id = @Id", ps);

        return (true, p.Id == 0 ? "Product added." : "Product updated.");
    }

    // Soft delete: old orders keep working, product just disappears from comparison
    public Task<int> SetProductActiveAsync(int id, bool active) =>
        _db.ExecuteAsync("UPDATE Products SET IsActive = @Active WHERE Id = @Id",
            new[] { DbHelper.Param("@Id", id), DbHelper.Param("@Active", active) });
}