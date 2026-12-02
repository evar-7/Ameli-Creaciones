namespace Ameli.Api.Domain;

public sealed class ProductCategory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid Revision { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class Supplier
{
    public Guid Revision { get; set; } = Guid.NewGuid();
    public string Address { get; set; } = "";
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public string ContactName { get; set; } = "";
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Notes { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class BaseProduct
{
    public DateTimeOffset? LastInventoryMovementAtUtc { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Sku { get; set; } = "AML-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
    public string CareInstructions { get; set; } = "";
    public string FitNotes { get; set; } = "";
    public string ColorsJson { get; set; } = "[]";
    public string GarmentType { get; set; } = "";
    public string Style { get; set; } = "";
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public string Description { get; set; } = "";
    public Guid CategoryId { get; set; }
    public Guid SupplierId { get; set; }
    public string Species { get; set; } = "";
    public string Material { get; set; } = "";
    public string Icon { get; set; } = "";
    public decimal UnitPrice { get; set; }
    public decimal UnitCost { get; set; }
    public int MinimumStock { get; set; }
    public byte[]? Image { get; set; }
    public string? ImageContentType { get; set; }
    public Guid Revision { get; set; } = Guid.NewGuid();
    public int StockQuantity { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
