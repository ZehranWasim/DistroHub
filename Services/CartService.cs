using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;

namespace DistroHub.Services;

public class CartItem
{
    public int ListingId { get; set; }   // DistributorProducts.Id
    public int Qty { get; set; }
}

// Keeps the cart in the browser session so a refresh doesn't empty it
public class CartService
{
    private const string Key = "distrohub_cart";
    private readonly ProtectedSessionStorage _storage;
    private List<CartItem> _items = new();
    private Task? _loadTask;

    public event Action? Changed;

    public CartService(ProtectedSessionStorage storage) => _storage = storage;

    public IReadOnlyList<CartItem> Items => _items;
    public int Count => _items.Count;   // number of different products in the cart

    public Task EnsureLoadedAsync() => _loadTask ??= LoadAsync();

    private async Task LoadAsync()
    {
        await Task.Yield();   // makes sure the retry logic below always works
        try
        {
            var result = await _storage.GetAsync<List<CartItem>>(Key);
            if (result.Success && result.Value != null) _items = result.Value;
            Changed?.Invoke();
        }
        catch
        {
            _loadTask = null;   // browser not ready yet, try again on the next call
        }
    }

    public async Task AddAsync(int listingId, int qty)
    {
        await EnsureLoadedAsync();
        var existing = _items.FirstOrDefault(i => i.ListingId == listingId);
        if (existing == null) _items.Add(new CartItem { ListingId = listingId, Qty = Math.Max(1, qty) });
        else existing.Qty += Math.Max(1, qty);
        await SaveAsync();
    }

    public async Task SetQuantityAsync(int listingId, int qty)
    {
        await EnsureLoadedAsync();
        var existing = _items.FirstOrDefault(i => i.ListingId == listingId);
        if (existing == null) return;
        existing.Qty = Math.Max(1, qty);
        await SaveAsync();
    }

    public async Task RemoveAsync(int listingId)
    {
        await EnsureLoadedAsync();
        _items.RemoveAll(i => i.ListingId == listingId);
        await SaveAsync();
    }

    public async Task ClearAsync()
    {
        _items = new List<CartItem>();
        await _storage.DeleteAsync(Key);
        Changed?.Invoke();
    }

    private async Task SaveAsync()
    {
        await _storage.SetAsync(Key, _items);
        Changed?.Invoke();
    }
}