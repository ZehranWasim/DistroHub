namespace DistroHub.Models;

public class User
{
    public int Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string? BusinessName { get; set; }
    public string? Phone { get; set; }
    public string? City { get; set; }
    public string? Address { get; set; }
    public bool IsApproved { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

public class Category
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Brand { get; set; } = string.Empty;
    public int CategoryId { get; set; }
    public string? CategoryName { get; set; }      // for display
    public string UnitType { get; set; } = "Carton";
    public string? PackSize { get; set; }
    public bool IsActive { get; set; } = true;
}

public class DistributorProduct
{
    public int Id { get; set; }
    public int DistributorId { get; set; }
    public int ProductId { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public int MinOrderQty { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
    // for display in lists
    public string? ProductName { get; set; }
    public string? Brand { get; set; }
    public string? UnitType { get; set; }
    public string? PackSize { get; set; }
}

public class BulkTier
{
    public int Id { get; set; }
    public int DistributorProductId { get; set; }
    public int MinQty { get; set; }
    public decimal DiscountedPrice { get; set; }
}

public class Order
{
    public int Id { get; set; }
    public int ShopkeeperId { get; set; }
    public int DistributorId { get; set; }
    public string Status { get; set; } = "Pending";
    public decimal TotalAmount { get; set; }
    public string? Notes { get; set; }
    public DateTime OrderDate { get; set; }
    // for display
    public string? ShopkeeperName { get; set; }
    public string? DistributorName { get; set; }
}

public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int DistributorProductId { get; set; }
    public int Qty { get; set; }
    public decimal UnitPriceAtOrder { get; set; }
    public decimal LineTotal { get; set; }
    public string? ProductName { get; set; }       // for display
}

// Maps one row of vw_ProductComparison (the Compare page)
public class ProductComparison
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Brand { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string UnitType { get; set; } = string.Empty;
    public string? PackSize { get; set; }
    public int DistributorId { get; set; }
    public string DistributorName { get; set; } = string.Empty;
    public string? DistributorCity { get; set; }
    public int DistributorProductId { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public int MinOrderQty { get; set; }
    public int? BulkMinQty { get; set; }
    public decimal? BulkPrice { get; set; }
    public int PriceRank { get; set; }             // 1 = cheapest
    public int BulkRank { get; set; }              // 1 = best bulk deal
}

// Maps one row of usp_SearchProducts (the Browse page)
public class ProductListItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Brand { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string UnitType { get; set; } = string.Empty;
    public string? PackSize { get; set; }
    public int DistributorCount { get; set; }
    public decimal? LowestPrice { get; set; }
}