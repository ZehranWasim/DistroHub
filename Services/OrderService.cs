using DistroHub.Data;
using DistroHub.Models;
using Microsoft.Data.SqlClient;

namespace DistroHub.Services;

public class CheckoutResult
{
    public List<int> OrderIds { get; } = new();
    public List<int> PlacedListingIds { get; } = new();
    public List<string> Errors { get; } = new();
}

public class ShopOrderSummary
{
    public int Id { get; set; }
    public string DistributorName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? City { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string? Notes { get; set; }
    public DateTime OrderDate { get; set; }
    public int ItemCount { get; set; }
}

public static class CartRules
{
    public static string? Issue(CartLineView l, int qty)
    {
        if (!l.Available) return "No longer available.";
        if (qty < l.MinOrderQty) return $"Minimum order is {l.MinOrderQty}.";
        if (qty > l.Stock) return l.Stock == 0 ? "Out of stock." : $"Only {l.Stock} in stock.";
        return null;
    }
}

public class OrderService
{
    private readonly DbHelper _db;

    public OrderService(DbHelper db) => _db = db;

    private sealed class CheckoutException : Exception
    {
        public CheckoutException(string message) : base(message) { }
    }

    public async Task<CheckoutResult> PlaceOrdersAsync(
        int shopkeeperId, IEnumerable<CartItem> cartItems, string? notes)
    {
        var result = new CheckoutResult();
        var items = cartItems
            .Where(i => i.Qty > 0)
            .GroupBy(i => i.ListingId)
            .Select(g => new CartItem { ListingId = g.Key, Qty = g.Sum(x => x.Qty) })
            .ToList();

        if (items.Count == 0)
        {
            result.Errors.Add("Your cart is empty.");
            return result;
        }

        notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (notes != null && notes.Length > 250) notes = notes[..250];

        var byDistributor = new Dictionary<int, List<CartItem>>();
        foreach (var item in items)
        {
            var owner = await _db.ScalarAsync<int>(
                "SELECT DistributorId FROM DistributorProducts WHERE Id = @Id",
                new[] { DbHelper.Param("@Id", item.ListingId) });

            if (owner == 0)
            {
                result.Errors.Add("An item in your cart no longer exists and was skipped.");
                continue;
            }
            if (!byDistributor.TryGetValue(owner, out var list))
                byDistributor[owner] = list = new List<CartItem>();
            list.Add(item);
        }

        foreach (var (distributorId, group) in byDistributor)
        {
            var (ok, orderId, error) = await PlaceSingleOrderAsync(shopkeeperId, distributorId, group, notes);
            if (ok)
            {
                result.OrderIds.Add(orderId);
                result.PlacedListingIds.AddRange(group.Select(g => g.ListingId));
            }
            else
            {
                result.Errors.Add(error);
            }
        }
        return result;
    }

    private async Task<(bool Success, int OrderId, string Error)> PlaceSingleOrderAsync(
        int shopkeeperId, int distributorId, List<CartItem> items, string? notes)
    {
        var distName = await _db.ScalarAsync<string>(
            "SELECT ISNULL(BusinessName, FullName) FROM Users WHERE Id = @Id",
            new[] { DbHelper.Param("@Id", distributorId) }) ?? "Distributor";

        await using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        try
        {
            var lines = new List<(int ListingId, int Qty, decimal UnitPrice)>();

            foreach (var item in items.OrderBy(i => i.ListingId))
            {
                int stock = 0, minQty = 0;
                bool available = false;
                string name = "";

                await using (var cmdLock = new SqlCommand(
                    @"SELECT dp.Stock, dp.MinOrderQty,
                             CASE WHEN dp.IsActive = 1 AND p.IsActive = 1
                                       AND u.IsActive = 1 AND u.IsApproved = 1 THEN 1 ELSE 0 END,
                             p.Brand + ' ' + p.Name
                      FROM DistributorProducts dp WITH (UPDLOCK, ROWLOCK)
                      JOIN Products p ON p.Id = dp.ProductId
                      JOIN Users u ON u.Id = dp.DistributorId
                      WHERE dp.Id = @Id", conn, tx))
                {
                    cmdLock.Parameters.AddWithValue("@Id", item.ListingId);
                    await using var reader = await cmdLock.ExecuteReaderAsync();
                    if (!await reader.ReadAsync())
                        throw new CheckoutException("An item in your cart no longer exists.");
                    stock = reader.GetInt32(0);
                    minQty = reader.GetInt32(1);
                    available = reader.GetInt32(2) == 1;
                    name = reader.GetString(3);
                }

                if (!available) throw new CheckoutException($"{name} is no longer available.");
                if (item.Qty < minQty) throw new CheckoutException($"{name}: minimum order is {minQty}.");
                if (item.Qty > stock)
                    throw new CheckoutException(stock == 0 ? $"{name} is out of stock." : $"{name}: only {stock} in stock.");

                decimal unitPrice;
                await using (var cmdPrice = new SqlCommand("SELECT dbo.fn_GetUnitPrice(@Id, @Qty)", conn, tx))
                {
                    cmdPrice.Parameters.AddWithValue("@Id", item.ListingId);
                    cmdPrice.Parameters.AddWithValue("@Qty", item.Qty);
                    unitPrice = Convert.ToDecimal(await cmdPrice.ExecuteScalarAsync());
                }

                lines.Add((item.ListingId, item.Qty, unitPrice));
            }

            int orderId;
            await using (var cmdOrder = new SqlCommand(
                @"INSERT INTO Orders (ShopkeeperId, DistributorId, Status, TotalAmount, Notes)
                  OUTPUT INSERTED.Id
                  VALUES (@S, @D, 'Pending', 0, @Notes)", conn, tx))
            {
                cmdOrder.Parameters.AddWithValue("@S", shopkeeperId);
                cmdOrder.Parameters.AddWithValue("@D", distributorId);
                cmdOrder.Parameters.AddWithValue("@Notes", (object?)notes ?? DBNull.Value);
                orderId = Convert.ToInt32(await cmdOrder.ExecuteScalarAsync());
            }

            foreach (var l in lines)
            {
                await using (var cmdItem = new SqlCommand(
                    @"INSERT INTO OrderItems (OrderId, DistributorProductId, Qty, UnitPriceAtOrder)
                      VALUES (@O, @L, @Qty, @Price)", conn, tx))
                {
                    cmdItem.Parameters.AddWithValue("@O", orderId);
                    cmdItem.Parameters.AddWithValue("@L", l.ListingId);
                    cmdItem.Parameters.AddWithValue("@Qty", l.Qty);
                    cmdItem.Parameters.AddWithValue("@Price", l.UnitPrice);
                    await cmdItem.ExecuteNonQueryAsync();
                }

                await using (var cmdStock = new SqlCommand(
                    @"UPDATE DistributorProducts
                      SET Stock = Stock - @Qty, UpdatedAt = SYSDATETIME()
                      WHERE Id = @L AND Stock >= @Qty", conn, tx))
                {
                    cmdStock.Parameters.AddWithValue("@L", l.ListingId);
                    cmdStock.Parameters.AddWithValue("@Qty", l.Qty);
                    if (await cmdStock.ExecuteNonQueryAsync() != 1)
                        throw new CheckoutException("Stock changed while placing the order. Please try again.");
                }
            }

            await using (var cmdTotal = new SqlCommand(
                @"UPDATE Orders
                  SET TotalAmount = (SELECT SUM(LineTotal) FROM OrderItems WHERE OrderId = @O)
                  WHERE Id = @O", conn, tx))
            {
                cmdTotal.Parameters.AddWithValue("@O", orderId);
                await cmdTotal.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            return (true, orderId, "");
        }
        catch (CheckoutException ex)
        {
            await tx.RollbackAsync();
            return (false, 0, $"{distName}: {ex.Message}");
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            return (false, 0, $"{distName}: the order could not be placed ({ex.Message})");
        }
    }

    public Task<List<ShopOrderSummary>> GetMyOrdersAsync(int shopkeeperId, string? status) =>
        _db.QueryAsync(
            @"SELECT o.Id, o.Status, o.TotalAmount, o.Notes, o.OrderDate,
                     u.BusinessName AS DistributorName, u.Phone, u.City,
                     (SELECT COUNT(*) FROM OrderItems oi WHERE oi.OrderId = o.Id) AS ItemCount
              FROM Orders o
              JOIN Users u ON u.Id = o.DistributorId
              WHERE o.ShopkeeperId = @S AND (@Status IS NULL OR o.Status = @Status)
              ORDER BY o.OrderDate DESC",
            r => new ShopOrderSummary
            {
                Id = r.Get<int>("Id"),
                DistributorName = r.Get<string?>("DistributorName") ?? "",
                Phone = r.Get<string?>("Phone"),
                City = r.Get<string?>("City"),
                Status = r.Get<string>("Status"),
                TotalAmount = r.Get<decimal>("TotalAmount"),
                Notes = r.Get<string?>("Notes"),
                OrderDate = r.Get<DateTime>("OrderDate"),
                ItemCount = r.Get<int>("ItemCount")
            },
            new[] { DbHelper.Param("@S", shopkeeperId), DbHelper.Param("@Status", status) });

    public Task<List<OrderItem>> GetOrderItemsAsync(int shopkeeperId, int orderId) =>
        _db.QueryAsync(
            @"SELECT oi.Id, oi.OrderId, oi.DistributorProductId, oi.Qty, oi.UnitPriceAtOrder, oi.LineTotal,
                     p.Brand + ' ' + p.Name + ISNULL(' (' + p.PackSize + ')', '') AS ProductName
              FROM OrderItems oi
              JOIN Orders o ON o.Id = oi.OrderId
              JOIN DistributorProducts dp ON dp.Id = oi.DistributorProductId
              JOIN Products p ON p.Id = dp.ProductId
              WHERE oi.OrderId = @OrderId AND o.ShopkeeperId = @S",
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
            new[] { DbHelper.Param("@OrderId", orderId), DbHelper.Param("@S", shopkeeperId) });

    public async Task<(bool Success, string Message)> CancelOrderAsync(int shopkeeperId, int orderId)
    {
        await using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        try
        {
            string? current;
            await using (var cmdGet = new SqlCommand(
                "SELECT Status FROM Orders WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND ShopkeeperId = @S",
                conn, tx))
            {
                cmdGet.Parameters.AddWithValue("@Id", orderId);
                cmdGet.Parameters.AddWithValue("@S", shopkeeperId);
                current = await cmdGet.ExecuteScalarAsync() as string;
            }

            if (current == null)
            {
                await tx.RollbackAsync();
                return (false, "Order not found.");
            }
            if (current != "Pending")
            {
                await tx.RollbackAsync();
                return (false, $"This order is already {current.ToLower()} and can't be cancelled here. Please contact the distributor.");
            }

            await using (var cmdSet = new SqlCommand(
                "UPDATE Orders SET Status = 'Cancelled' WHERE Id = @Id", conn, tx))
            {
                cmdSet.Parameters.AddWithValue("@Id", orderId);
                await cmdSet.ExecuteNonQueryAsync();
            }

            await using (var cmdStock = new SqlCommand(
                @"UPDATE dp SET dp.Stock = dp.Stock + oi.Qty
                  FROM DistributorProducts dp
                  JOIN OrderItems oi ON oi.DistributorProductId = dp.Id
                  WHERE oi.OrderId = @Id", conn, tx))
            {
                cmdStock.Parameters.AddWithValue("@Id", orderId);
                await cmdStock.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            return (true, $"Order #{orderId} cancelled.");
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            return (false, "Could not cancel the order: " + ex.Message);
        }
    }
}
