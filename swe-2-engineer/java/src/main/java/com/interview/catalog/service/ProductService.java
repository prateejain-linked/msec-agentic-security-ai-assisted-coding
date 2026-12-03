package com.interview.catalog.service;

import com.interview.catalog.model.CreateProductRequest;
import com.interview.catalog.model.Product;
import com.interview.catalog.model.UpdateProductRequest;
import com.interview.catalog.simulated.SimulatedBlobContainer;
import com.interview.catalog.simulated.SimulatedCosmosContainer;
import com.interview.catalog.simulated.SimulatedQueue;
import org.springframework.stereotype.Service;

import java.util.Comparator;
import java.util.List;
import java.util.UUID;

/**
 * Business logic for the product catalog. Talks to the simulated Cosmos container
 * (products), Blob container (images) and Queue (events).
 */
@Service
public class ProductService {
    private final SimulatedCosmosContainer<Product> products;
    private final SimulatedBlobContainer images;
    private final SimulatedQueue events;

    public ProductService(
            SimulatedCosmosContainer<Product> products,
            SimulatedBlobContainer images,
            SimulatedQueue events) {
        this.products = products;
        this.images = images;
        this.events = events;
        seed();
    }

    /** Seeds a deterministic data set used by the pagination tests. */
    private void seed() {
        for (int i = 1; i <= 12; i++) {
            Product product = new Product(
                    "demo-" + i,
                    "Demo Product " + i,
                    "demo",
                    10 + i,
                    i,
                    null);
            products.createItem(product);
        }
    }

    public ServiceResult<List<Product>> list(String category, int page, int pageSize) {
        if (page < 1 || pageSize < 1) {
            return ServiceResult.badRequest("Page and page size must be positive");
        }

        List<Product> all = products.query(p ->
                category == null || p.getCategory().equalsIgnoreCase(category));

        List<Product> items = all.stream()
                .sorted(Comparator.comparing(Product::getId))
                .skip(((long) page - 1) * pageSize)
                .limit(pageSize)
                .toList();

        return ServiceResult.ok(items);
    }

    public ServiceResult<Product> get(String id) {
        Product product = products.readItem(id);

        if (product == null) {
            return ServiceResult.notFound("Product '" + id + "' not found");
        }
        return ServiceResult.ok(product);
    }

    public ServiceResult<Product> create(CreateProductRequest request) {
        if (request.price() <= 0) {
            return ServiceResult.badRequest("Price must be positive");
        }

        Product product = new Product();
        product.setId(UUID.randomUUID().toString());
        product.setName(request.name());
        product.setCategory(request.category());
        product.setPrice(request.price());
        product.setStock(request.stock());

        Product created = products.createItem(product);
        return ServiceResult.created(created);
    }

    public ServiceResult<Product> update(String id, UpdateProductRequest request) {
        Product existing = products.readItem(id);
        if (existing == null) {
            return ServiceResult.notFound("Product '" + id + "' not found");
        }

        existing.setName(request.name());
        existing.setCategory(request.category());
        existing.setPrice(request.price());
        existing.setStock(request.stock());

        Product updated = products.replaceItem(existing);
        return ServiceResult.ok(updated);
    }

    public ServiceResult<Product> delete(String id) {
        boolean removed = products.deleteItem(id);
        if (removed) {
            return ServiceResult.noContent();
        }
        return ServiceResult.notFound("Product '" + id + "' not found");
    }

    /**
     * BONUS: attach an image to a product. The expected end-to-end behaviour is:
     *   1. validate the product exists (404 otherwise),
     *   2. upload the bytes to the simulated Blob container,
     *   3. persist the resulting blob URL on the product (imageUrl),
     *   4. publish an "ImageAdded" event onto the simulated Queue.
     */
    public ServiceResult<Product> attachImage(String id, byte[] content, String contentType) {
        Product product = products.readItem(id);
        if (product == null) {
            return ServiceResult.notFound("Product '" + id + "' not found");
        }

        String imageUrl = images.upload(id + "-" + UUID.randomUUID(), content);
        product.setImageUrl(imageUrl);
        Product updated = products.replaceItem(product);
        events.sendMessage("ImageAdded:" + id);
        return ServiceResult.ok(updated);
    }
}