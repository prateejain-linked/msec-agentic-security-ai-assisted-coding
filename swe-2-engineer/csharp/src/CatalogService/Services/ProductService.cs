using System.Text.Json;
using CatalogService.Models;
using CatalogService.Simulated;

namespace CatalogService.Services;

/// <summary>
/// Business logic for the product catalog. Talks to the simulated Cosmos
/// container (products), Blob container (images) and Queue (events).
/// </summary>
public class ProductService
{
    private readonly SimulatedCosmosContainer<Product> _products;
    private readonly SimulatedBlobContainer _images;
    private readonly SimulatedQueue _events;

    public ProductService(
        SimulatedCosmosContainer<Product> products,
        SimulatedBlobContainer images,
        SimulatedQueue events)
    {
        _products = products;
        _images = images;
        _events = events;
        Seed();
    }

    /// <summary>Seeds a deterministic data set used by the pagination tests.</summary>
    private void Seed()
    {
        for (var i = 1; i <= 12; i++)
        {
            var p = new Product
            {
                Id = $"demo-{i}",
                Name = $"Demo Product {i}",
                Category = "demo",
                Price = 10m + i,
                Stock = i
            };
            _products.CreateItemAsync(p);
        }
    }

    public async Task<ServiceResult<IReadOnlyList<Product>>> ListAsync(string? category, int page, int pageSize)
    {
        if (page < 1 || pageSize < 1)
        {
            return ServiceResult<IReadOnlyList<Product>>.BadRequest("page and pageSize must be at least 1.");
        }

        var all = await _products.QueryAsync(p =>
            category is null || p.Category.Equals(category, StringComparison.OrdinalIgnoreCase));

        // long arithmetic avoids int overflow for very large page numbers.
        var skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        IReadOnlyList<Product> items = all
            .OrderBy(p => p.Id, StringComparer.Ordinal)
            .Skip(skip)
            .Take(pageSize)
            .ToList();

        return ServiceResult<IReadOnlyList<Product>>.Ok(items);
    }

    public async Task<ServiceResult<Product>> GetAsync(string id)
    {
        var product = await _products.ReadItemAsync(id);
        return product is null
            ? ServiceResult<Product>.NotFound($"Product '{id}' not found")
            : ServiceResult<Product>.Ok(product);
    }

    public async Task<ServiceResult<Product>> CreateAsync(CreateProductRequest request)
    {
        var error = Validate(request.Name, request.Category, request.Price, request.Stock);
        if (error is not null)
        {
            return ServiceResult<Product>.BadRequest(error);
        }

        var product = new Product
        {
            Id = Guid.NewGuid().ToString(),
            Name = request.Name,
            Category = request.Category,
            Price = request.Price,
            Stock = request.Stock
        };

        var created = await _products.CreateItemAsync(product);
        return ServiceResult<Product>.Created(created);
    }

    public async Task<ServiceResult<Product>> UpdateAsync(string id, UpdateProductRequest request)
    {
        var existing = await _products.ReadItemAsync(id);
        if (existing is null)
        {
            return ServiceResult<Product>.NotFound($"Product '{id}' not found");
        }

        var error = Validate(request.Name, request.Category, request.Price, request.Stock);
        if (error is not null)
        {
            return ServiceResult<Product>.BadRequest(error);
        }

        existing.Name = request.Name;
        existing.Category = request.Category;
        existing.Price = request.Price;
        existing.Stock = request.Stock;

        var updated = await _products.ReplaceItemAsync(existing);
        return ServiceResult<Product>.Ok(updated);
    }

    public async Task<ServiceResult<Product>> DeleteAsync(string id)
    {
        var removed = await _products.DeleteItemAsync(id);
        return removed
            ? ServiceResult<Product>.NoContent()
            : ServiceResult<Product>.NotFound($"Product '{id}' not found");
    }

    /// <summary>
    /// Attaches an image to a product: uploads the bytes to Blob storage, persists
    /// the blob URL on the product, and publishes an "ImageAdded" event.
    /// </summary>
    public async Task<ServiceResult<Product>> AttachImageAsync(string id, byte[] content, string contentType)
    {
        var product = await _products.ReadItemAsync(id);
        if (product is null)
        {
            return ServiceResult<Product>.NotFound($"Product '{id}' not found");
        }

        if (content.Length == 0)
        {
            return ServiceResult<Product>.BadRequest("Image content must not be empty.");
        }

        var blobName = $"{id}/{Guid.NewGuid():N}";
        product.ImageUrl = await _images.UploadAsync(blobName, content);
        var updated = await _products.ReplaceItemAsync(product);

        await _events.SendMessageAsync(JsonSerializer.Serialize(new
        {
            type = "ImageAdded",
            productId = id,
            imageUrl = product.ImageUrl,
            contentType
        }));

        return ServiceResult<Product>.Ok(updated);
    }

    private static string? Validate(string? name, string? category, decimal price, int stock)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Name is required.";
        if (string.IsNullOrWhiteSpace(category)) return "Category is required.";
        if (price <= 0) return "Price must be greater than zero.";
        if (stock < 0) return "Stock cannot be negative.";
        return null;
    }
}
