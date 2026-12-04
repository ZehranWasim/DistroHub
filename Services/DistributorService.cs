using DistroHub.Data;
using DistroHub.Models;
using Microsoft.Data.SqlClient;

namespace DistroHub.Services;

public class DistributorStats
{
    public int ActiveListings { get; set; }
    public int LowStock { get; set; }
    public int PendingOrders { get; set; }
    public int ConfirmedOrders { get; set; }
    public decimal DeliveredSales { get; set; }
}

public class OrderSummary
{
    public int Id { get; set; }
    public string ShopName { get; set; } = string.Empty;
    public string? OwnerName { get; set; }
    public string? Phone { get; set; }
    public string? City { get; set; }
    public string? Address { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string? Notes { get; set; }
    public DateTime OrderDate { get; set; }
}

public class DistributorService
{
    private readonly DbHelper _db;

    public DistributorService(DbHelper db) => _db = db;

    // ---------------- Dashboard ----------------

    public async Task<DistributorStats> GetStatsAsync(int distributorId)
    {
        var stats = await _db.QuerySingleAsync(
            @"SELECT
                (SELECT COUNT(*) FROM DistributorProducts WHERE DistributorId = @Id AND IsActive = 1) AS ActiveListings,
                (SELECT COUNT(*) FROM DistributorProducts WHERE DistributorId = @Id AND IsActive = 1 AND Stock <= 10) AS LowStock,
                (SELECT COUNT(*) FROM Orders WHERE DistributorId = @Id AND Status = 'Pending') AS Pending,
                (SELECT COUNT(*) FROM Orders WHERE DistributorId = @Id AND Status = 'Confirmed') AS Confirmed,
                (SELECT ISNULL(SUM(TotalAmount), 0) FROM Orders WHERE DistributorId = @Id AND Status = 'Delivered') AS Sales",
            r => new DistributorStats
            {
                ActiveListings = r.Get<int>("ActiveListings"),
                LowStock = r.Get<int>("LowStock"),
                PendingOrders = r.Get<int>("Pending"),
                ConfirmedOrders = r.Get<int>("Confirmed"),
                DeliveredSales = r.Get<decimal>("Sales")
            },
            new[] { DbHelper.Param("@Id", distributorId) });
        return stats ?? new DistributorStats();
    }

    // ---------------- Listings ----------------

    private const string ListingSelect =
        @"SELECT dp.Id, dp.DistributorId, dp.ProductId, dp.Price, dp.Stock, dp.MinOrderQty,
                 dp.IsActive, dp.UpdatedAt,
                 p.Name AS ProductName, p.Brand, p.UnitType, p.PackSize
          FROM DistributorProducts dp
          JOIN Products p ON p.Id = dp.ProductId ";

    private static DistributorProduct MapListing(SqlDataReader r) => new()
    {
        Id = r.Get<int>("Id"),
        DistributorId = r.Get<int>("DistributorId"),
        ProductId = r.Get<int>("ProductId"),
        Price = r.Get<decimal>("Price"),
        Stock = r.Get<int>("Stock"),
        MinOrderQty = r.Get<int>("MinOrderQty"),
        IsActive = r.Get<bool>("IsActive"),
        UpdatedAt = r.Get<DateTime>("UpdatedAt"),
        ProductName = r.Get<string?>("ProductName"),
        Brand = r.Get<string?>("Brand"),
        UnitType = r.Get<string?>("UnitType"),
        PackSize = r.Get<string?>("PackSize")
    };

    public Task<List<DistributorProduct>> GetListingsAsync(int distributorId) =>
        _db.QueryAsync(ListingSelect + "WHERE dp.DistributorId = @Id ORDER BY p.Name",
            MapListing, new[] { DbHelper.Param("@Id", distributorId) });

    private Task<DistributorProduct?> GetListingAsync(int distributorId, int listingId) =>
        _db.QuerySingleAsync(ListingSelect + "WHERE dp.Id = @Id AND dp.DistributorId = @Dist",
            MapListing,
            new[] { DbHelper.Param("@Id", listingId), DbHelper.Param("@Dist", distributorId) });

    // Master products this distributor hasn't listed yet (for the Add dropdown)
    public Task<List<Product>> GetUnlistedProductsAsync(int distributorId) =>
        _db.QueryAsync(
            @"SELECT p.Id, p.Name, p.Brand, p.CategoryId, c.Name AS CategoryName,
                     p.UnitType, p.PackSize, p.IsActive
              FROM Products p
              JOIN Categories c ON c.Id = p.CategoryId
              WHERE p.IsActive = 1
                AND NOT EXISTS (SELECT 1 FROM DistributorProducts dp
                                WHERE dp.ProductId = p.Id AND dp.DistributorId = @Id)
              ORDER BY p.Name",
            r => new Product
            {
                Id = r.Get<int>("Id"),
                Name = r.Get<string>("Name"),
                Brand = r.Get<string>("Brand"),
                CategoryId = r.Get<int>("CategoryId"),
                CategoryName = r.Get<string?>("CategoryName"),
                UnitType = r.Get<string>("UnitType"),
                PackSize = r.Get<string?>("PackSize"),
                IsActive = r.Get<bool>("IsActive")
            },
            new[] { DbHelper.Param("@Id", distributorId) });

    // listingId = 0 means add, otherwise update
    public async Task<(bool Success, string Message)> SaveListingAsync(
        int distributorId, int listingId, int productId, decimal price, int stock, int minOrderQty)
    {
        if (price <= 0 || price > 10_000_000) return (false, "Enter a valid price (more than 0).");
        if (stock < 0) return (false, "Stock can't be negative.");
        if (minOrderQty < 1) return (false, "Minimum order quantity must be at least 1.");
        price = Math.Round(price, 2);

        if (listingId == 0)
        {
            var productOk = await _db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM Products WHERE Id = @P AND IsActive = 1",
                new[] { DbHelper.Param("@P", productId) });
            if (productOk == 0) return (false, "Please choose a valid product.");

            var exists = await _db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM DistributorProducts WHERE DistributorId = @D AND ProductId = @P",
                new[] { DbHelper.Param("@D", distributorId), DbHelper.Param("@P", productId) });
            if (exists > 0) return (false, "You already list this product. Edit the existing listing instead.");

            await _db.ExecuteAsync(
                @"INSERT INTO DistributorProducts (DistributorId, ProductId, Price, Stock, MinOrderQty)
                  VALUES (@D, @P, @Price, @Stock, @Min)",
                new[]
                {
                    DbHelper.Param("@D", distributorId), DbHelper.Param("@P", productId),
                    DbHelper.Param("@Price", price), DbHelper.Param("@Stock", stock),
                    DbHelper.Param("@Min", minOrderQty)
                });
            return (true, "Listing added.");
        }

        var current = await GetListingAsync(distributorId, listingId);
        if (current == null) return (false, "Listing not found.");

        // existing bulk tiers must still make sense with the new price / min qty
        var conflicts = await _db.ScalarAsync<int>(
            @"SELECT COUNT(*) FROM BulkTiers
              WHERE DistributorProductId = @Id AND (DiscountedPrice >= @Price OR MinQty < @Min)",
            new[]
            {
                DbHelper.Param("@Id", listingId), DbHelper.Param("@Price", price),
                DbHelper.Param("@Min", minOrderQty)
            });
        if (conflicts > 0)
            return (false, "Some bulk tiers conflict with this price or minimum quantity. Remove or adjust them first.");

        await _db.ExecuteAsync(
            @"UPDATE DistributorProducts
              SET Price = @Price, Stock = @Stock, MinOrderQty = @Min, UpdatedAt = SYSDATETIME()
              WHERE Id = @Id AND DistributorId = @D",
            new[]
            {
                DbHelper.Param("@Id", listingId), DbHelper.Param("@D", distributorId),
                DbHelper.Param("@Price", price), DbHelper.Param("@Stock", stock),
                DbHelper.Param("@Min", minOrderQty)
            });
        return (true, "Listing updated.");
    }

    public Task<int> SetListingActiveAsync(int distributorId, int listingId, bool active) =>
        _db.ExecuteAsync(
            @"UPDATE DistributorProducts SET IsActive = @Active, UpdatedAt = SYSDATETIME()
              WHERE Id = @Id AND DistributorId = @D",
            new[]
            {
                DbHelper.Param("@Id", listingId), DbHelper.Param("@D", distributorId),
                DbHelper.Param("@Active", active)
            });

    // ---------------- Bulk tiers ----------------

    // All tiers of all this distributor's listings in one query
    public Task<List<BulkTier>> GetTiersAsync(int distributorId) =>
        _db.QueryAsync(
            @"SELECT bt.Id, bt.DistributorProductId, bt.MinQty, bt.DiscountedPrice
              FROM BulkTiers bt
              JOIN DistributorProducts dp ON dp.Id = bt.DistributorProductId
              WHERE dp.DistributorId = @Id
              ORDER BY bt.DistributorProductId, bt.MinQty",
            r => new BulkTier
            {
                Id = r.Get<int>("Id"),
                DistributorProductId = r.Get<int>("DistributorProductId"),
                MinQty = r.Get<int>("MinQty"),
                DiscountedPrice = r.Get<decimal>("DiscountedPrice")
            },
            new[] { DbHelper.Param("@Id", distributorId) });

    public async Task<(bool Success, string Message)> AddTierAsync(
        int distributorId, int listingId, int minQty, decimal price)
    {
        var listing = await GetListingAsync(distributorId, listingId);
        if (listing == null) return (false, "Listing not found.");

        if (minQty < 2) return (false, "Bulk quantity must be 2 or more.");
        if (minQty < listing.MinOrderQty)
            return (false, $"Bulk quantity can't be below the minimum order ({listing.MinOrderQty}).");
        if (price <= 0) return (false, "Enter a valid bulk price.");
        price = Math.Round(price, 2);
        if (price >= listing.Price)
            return (false, $"Bulk price must be lower than the normal price (Rs. {listing.Price:#,##0.##}).");

        var existing = await _db.QueryAsync(
            "SELECT MinQty, DiscountedPrice FROM BulkTiers WHERE DistributorProductId = @Id",
            r => (MinQty: r.Get<int>("MinQty"), Price: r.Get<decimal>("DiscountedPrice")),
            new[] { DbHelper.Param("@Id", listingId) });

        if (existing.Any(t => t.MinQty == minQty))
            return (false, $"A tier for {minQty} units already exists.");
        if (existing.Any(t => t.MinQty < minQty && price >= t.Price))
            return (false, "A bigger quantity must have a lower price than the smaller-quantity tiers.");
        if (existing.Any(t => t.MinQty > minQty && price <= t.Price))
            return (false, "A smaller quantity must have a higher price than the bigger-quantity tiers.");

        await _db.ExecuteAsync(
            @"INSERT INTO BulkTiers (DistributorProductId, MinQty, DiscountedPrice)
              VALUES (@Id, @Qty, @Price)",
            new[]
            {
                DbHelper.Param("@Id", listingId), DbHelper.Param("@Qty", minQty),
                DbHelper.Param("@Price", price)
            });
        return (true, "Bulk tier added.");
    }

    public Task<int> DeleteTierAsync(int distributorId, int tierId) =>
        _db.ExecuteAsync(
            @"DELETE bt FROM BulkTiers bt
              JOIN DistributorProducts dp ON dp.Id = bt.DistributorProductId
              WHERE bt.Id = @TierId AND dp.DistributorId = @D",
            new[] { DbHelper.Param("@TierId", tierId), DbHelper.Param("@D", distributorId) });

    // ---------------- Orders ----------------

    // status = null means all
    public Task<List<OrderSummary>> GetOrdersAsync(int distributorId, string? status) =>
        _db.QueryAsync(
            @"SELECT o.Id, o.Status, o.TotalAmount, o.Notes, o.OrderDate,
                     u.BusinessName AS ShopName, u.FullName AS OwnerName,
                     u.Phone, u.City, u.Address
              FROM Orders o
              JOIN Users u ON u.Id = o.ShopkeeperId
              WHERE o.DistributorId = @D AND (@Status IS NULL OR o.Status = @Status)
              ORDER BY o.OrderDate DESC",
            r => new OrderSummary
            {
                Id = r.Get<int>("Id"),
                ShopName = r.Get<string?>("ShopName") ?? "",
                OwnerName = r.Get<string?>("OwnerName"),
                Phone = r.Get<string?>("Phone"),
                City = r.Get<string?>("City"),
                Address = r.Get<string?>("Address"),
                Status = r.Get<string>("Status"),
                TotalAmount = r.Get<decimal>("TotalAmount"),
                Notes = r.Get<string?>("Notes"),
                OrderDate = r.Get<DateTime>("OrderDate")
            },
            new[] { DbHelper.Param("@D", distributorId), DbHelper.Param("@Status", status) });

    public Task<List<OrderItem>> GetOrderItemsAsync(int distributorId, int orderId) =>
        _db.QueryAsync(
            @"SELECT oi.Id, oi.OrderId, oi.DistributorProductId, oi.Qty, oi.UnitPriceAtOrder, oi.LineTotal,
                     p.Brand + ' ' + p.Name + ISNULL(' (' + p.PackSize + ')', '') AS ProductName
              FROM OrderItems oi
              JOIN Orders o ON o.Id = oi.OrderId
              JOIN DistributorProducts dp ON dp.Id = oi.DistributorProductId
              JOIN Products p ON p.Id = dp.ProductId
              WHERE oi.OrderId = @OrderId AND o.DistributorId = @D",
            r => new OrderItem
            {
                Id = r.Get<int>("Id"),
                OrderId = r.Get<int>("OrderId"),
                DistributorProductId = r.Get<int>("DistributorProductId"),
                Qty = r.Get<int>("Qty"),
                UnitPriceAtOrder = r.Get<decimal>("UnitPriceAtOrder"),
                LineTotal = r.Get<decimal>("LineTotal"),
                ProductName = r.Get<string?>("ProductName")
            },
            new[] { DbHelper.Param("@OrderId", orderId), DbHelper.Param("@D", distributorId) });

    // Allowed: Pending -> Confirmed/Cancelled, Confirmed -> Delivered/Cancelled.
    // Cancelling gives the stock back. Everything happens in one transaction.
    public async Task<(bool Success, string Message)> UpdateOrderStatusAsync(
        int distributorId, int orderId, string newStatus)
    {
        await using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        try
        {
            string? current;
            await using (var cmdGet = new SqlCommand(
                "SELECT Status FROM Orders WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND DistributorId = @D",
                conn, tx))
            {
                cmdGet.Parameters.AddWithValue("@Id", orderId);
                cmdGet.Parameters.AddWithValue("@D", distributorId);
                current = await cmdGet.ExecuteScalarAsync() as string;
            }

            if (current == null)
            {
                await tx.RollbackAsync();
                return (false, "Order not found.");
            }

            bool allowed =
                (current == "Pending" && (newStatus == "Confirmed" || newStatus == "Cancelled")) ||
                (current == "Confirmed" && (newStatus == "Delivered" || newStatus == "Cancelled"));
            if (!allowed)
            {
                await tx.RollbackAsync();
                return (false, $"An order that is {current} can't be changed to {newStatus}.");
            }

            await using (var cmdSet = new SqlCommand(
                "UPDATE Orders SET Status = @Status WHERE Id = @Id", conn, tx))
            {
                cmdSet.Parameters.AddWithValue("@Status", newStatus);
                cmdSet.Parameters.AddWithValue("@Id", orderId);
                await cmdSet.ExecuteNonQueryAsync();
            }

            if (newStatus == "Cancelled")
            {
                await using var cmdStock = new SqlCommand(
                    @"UPDATE dp SET dp.Stock = dp.Stock + oi.Qty
                      FROM DistributorProducts dp
                      JOIN OrderItems oi ON oi.DistributorProductId = dp.Id
                      WHERE oi.OrderId = @Id", conn, tx);
                cmdStock.Parameters.AddWithValue("@Id", orderId);
                await cmdStock.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            return (true, $"Order #{orderId} marked as {newStatus}.");
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            return (false, "Could not update the order: " + ex.Message);
        }
    }
}