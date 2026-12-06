using System.Data;
using DistroHub.Data;
using DistroHub.Models;
using Microsoft.Data.SqlClient;

namespace DistroHub.Services;

public static class PricingHelper
{
    // Best price for a quantity: the normal price, or the lowest tier the quantity qualifies for
    public static decimal UnitPrice(decimal basePrice, IEnumerable<BulkTier> tiers, int qty)
    {
        var best = basePrice;
        foreach (var t in tiers)
            if (qty >= t.MinQty && t.DiscountedPrice < best) best = t.DiscountedPrice;
        return best;
    }

    // The next tier the buyer hasn't reached yet that would lower their price
    public static BulkTier? NextTier(decimal basePrice, IEnumerable<BulkTier> tiers, int qty)
    {
        var current = UnitPrice(basePrice, tiers, qty);
        return tiers.Where(t => t.MinQty > qty && t.DiscountedPrice < current)
                    .OrderBy(t => t.MinQty)
                    .FirstOrDefault();
    }
}

public class CartLineView
{
    public int ListingId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? PackSize { get; set; }
    public string UnitType { get; set; } = string.Empty;
    public int DistributorId { get; set; }
    public string DistributorName { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public int MinOrderQty { get; set; }
    public bool Available { get; set; }
    public List<BulkTier> Tiers { get; set; } = new();

    public decimal UnitPriceFor(int qty) => PricingHelper.UnitPrice(Price, Tiers, qty);
}

public class ShopService
{
    private readonly DbHelper _db;

    public ShopService(DbHelper db) => _db = db;

    private static (string Clause, SqlParameter[] Params) InClause(List<int> ids)
    {
        var names = ids.Select((_, i) => "@id" + i);
        var ps = ids.Select((id, i) => new SqlParameter("@id" + i, id)).ToArray();
        return (string.Join(",", names), ps);
    }

    // ---------------- Browse ----------------

    public async Task<(List<ProductListItem> Items, int Total)> SearchProductsAsync(
        string? search, int categoryId, int page, int pageSize)
    {
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        int? cat = categoryId > 0 ? categoryId : null;

        var items = await _db.QueryAsync(
            "usp_SearchProducts",
            r => new ProductListItem
            {
                Id = r.Get<int>("Id"),
                Name = r.Get<string>("Name"),
                Brand = r.Get<string>("Brand"),
                CategoryName = r.Get<string>("CategoryName"),
                UnitType = r.Get<string>("UnitType"),
                PackSize = r.Get<string?>("PackSize"),
                DistributorCount = r.Get<int>("DistributorCount"),
                LowestPrice = r.Get<decimal?>("LowestPrice")
            },
            new[]
            {
                DbHelper.Param("@Search", search), DbHelper.Param("@CategoryId", cat),
                DbHelper.Param("@PageNumber", page), DbHelper.Param("@PageSize", pageSize)
            },
            CommandType.StoredProcedure);

        var total = await _db.ScalarAsync<int>(
            @"SELECT COUNT(*) FROM Products p
              WHERE p.IsActive = 1
                AND (@Search IS NULL OR p.Name LIKE '%' + @Search + '%' OR p.Brand LIKE '%' + @Search + '%')
                AND (@CategoryId IS NULL OR p.CategoryId = @CategoryId)",
            new[] { DbHelper.Param("@Search", search), DbHelper.Param("@CategoryId", cat) });

        return (items, total);
    }

    // ---------------- Compare ----------------

    public Task<Product?> GetProductAsync(int productId) =>
        _db.QuerySingleAsync(
            @"SELECT p.Id, p.Name, p.Brand, p.CategoryId, c.Name AS CategoryName,
                     p.UnitType, p.PackSize, p.IsActive
              FROM Products p
              JOIN Categories c ON c.Id = p.CategoryId
              WHERE p.Id = @Id AND p.IsActive = 1",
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
            new[] { DbHelper.Param("@Id", productId) });

    public Task<List<ProductComparison>> GetComparisonAsync(int productId) =>
        _db.QueryAsync(
            "usp_GetProductComparison",
            r => new ProductComparison
            {
                ProductId = r.Get<int>("ProductId"),
                ProductName = r.Get<string>("ProductName"),
                Brand = r.Get<string>("Brand"),
                CategoryName = r.Get<string>("CategoryName"),
                UnitType = r.Get<string>("UnitType"),
                PackSize = r.Get<string?>("PackSize"),
                DistributorId = r.Get<int>("DistributorId"),
                DistributorName = r.Get<string>("DistributorName"),
                DistributorCity = r.Get<string?>("DistributorCity"),
                DistributorProductId = r.Get<int>("DistributorProductId"),
                Price = r.Get<decimal>("Price"),
                Stock = r.Get<int>("Stock"),
                MinOrderQty = r.Get<int>("MinOrderQty"),
                BulkMinQty = r.Get<int?>("BulkMinQty"),
                BulkPrice = r.Get<decimal?>("BulkPrice"),
                PriceRank = r.Get<int>("PriceRank"),
                BulkRank = r.Get<int>("BulkRank")
            },
            new[] { DbHelper.Param("@ProductId", productId) },
            CommandType.StoredProcedure);

    public async Task<List<BulkTier>> GetTiersForListingsAsync(IEnumerable<int> listingIds)
    {
        var ids = listingIds.Distinct().ToList();
        if (ids.Count == 0) return new List<BulkTier>();

        var (clause, ps) = InClause(ids);
        return await _db.QueryAsync(
            $@"SELECT Id, DistributorProductId, MinQty, DiscountedPrice
               FROM BulkTiers WHERE DistributorProductId IN ({clause}) ORDER BY MinQty",
            r => new BulkTier
            {
                Id = r.Get<int>("Id"),
                DistributorProductId = r.Get<int>("DistributorProductId"),
                MinQty = r.Get<int>("MinQty"),
                DiscountedPrice = r.Get<decimal>("DiscountedPrice")
            },
            ps);
    }

    // ---------------- Cart ----------------

    public async Task<List<CartLineView>> GetCartLinesAsync(IEnumerable<CartItem> items)
    {
        var ids = items.Select(i => i.ListingId).Distinct().ToList();
        if (ids.Count == 0) return new List<CartLineView>();

        var (clause, ps) = InClause(ids);
        var lines = await _db.QueryAsync(
            $@"SELECT dp.Id AS ListingId, dp.ProductId, dp.Price, dp.Stock, dp.MinOrderQty,
                      dp.IsActive AS ListingActive,
                      p.Name, p.Brand, p.UnitType, p.PackSize, p.IsActive AS ProductActive,
                      u.Id AS DistributorId, u.BusinessName AS DistributorName,
                      u.IsActive AS DistActive, u.IsApproved AS DistApproved
               FROM DistributorProducts dp
               JOIN Products p ON p.Id = dp.ProductId
               JOIN Users u ON u.Id = dp.DistributorId
               WHERE dp.Id IN ({clause})",
            r => new CartLineView
            {
                ListingId = r.Get<int>("ListingId"),
                ProductId = r.Get<int>("ProductId"),
                ProductName = r.Get<string>("Brand") + " " + r.Get<string>("Name"),
                PackSize = r.Get<string?>("PackSize"),
                UnitType = r.Get<string>("UnitType"),
                DistributorId = r.Get<int>("DistributorId"),
                DistributorName = r.Get<string?>("DistributorName") ?? "",
                Price = r.Get<decimal>("Price"),
                Stock = r.Get<int>("Stock"),
                MinOrderQty = r.Get<int>("MinOrderQty"),
                Available = r.Get<bool>("ListingActive") && r.Get<bool>("ProductActive")
                            && r.Get<bool>("DistActive") && r.Get<bool>("DistApproved")
            },
            ps);

        var tiers = await GetTiersForListingsAsync(ids);
        foreach (var l in lines)
            l.Tiers = tiers.Where(t => t.DistributorProductId == l.ListingId)
                            .OrderBy(t => t.MinQty).ToList();

        return lines.OrderBy(l => l.DistributorName).ThenBy(l => l.ProductName).ToList();
    }
}