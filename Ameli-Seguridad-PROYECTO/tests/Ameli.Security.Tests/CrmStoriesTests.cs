using System.Net;
using System.Net.Http.Json;
using Ameli.Api.Domain;
using Ameli.Contracts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ameli.Security.Tests;

public sealed class CrmStoriesTests(SecurityFixture f) : IClassFixture<SecurityFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => f.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<Guid> Product(int stock = 20, decimal price = 5000m)
    {
        return await f.Db(async db =>
        {
            var category = new ProductCategory { Name = "CRM-Cat", NormalizedName = "CRM-CAT" };
            var supplier = new Supplier { Name = "CRM-Sup", NormalizedName = "CRM-SUP", Email = "crm-sup@example.test", NormalizedEmail = "CRM-SUP@EXAMPLE.TEST" };
            var product = new BaseProduct
            {
                Name = "CRM-Producto",
                NormalizedName = "CRM-PRODUCTO",
                Sku = "CRM-001",
                CategoryId = category.Id,
                SupplierId = supplier.Id,
                Species = "Perro",
                Material = "Algodón",
                StockQuantity = stock,
                UnitPrice = price
            };
            db.Categories.Add(category);
            db.Suppliers.Add(supplier);
            db.BaseProducts.Add(product);
            await db.SaveChangesAsync();
            return product.Id;
        });
    }

    private async Task<Guid> Address()
    {
        using var client = f.Http(await f.Login());
        var response = await client.PostAsJsonAsync("/api/v1/customer/addresses", new DeliveryAddressRequest
        {
            Province = "San José",
            Canton = "San José",
            District = "Carmen",
            ExactAddress = "Casa CRM",
            Reference = "Frente al parque",
            IsDefault = true
        });
        var address = (await response.Content.ReadFromJsonAsync<DeliveryAddressView>())!;
        return address.Id;
    }

    private static CheckoutRequest Payment(Guid addressId) => new()
    {
        RequestId = Guid.NewGuid(),
        AddressId = addressId,
        CardNumber = "4242424242424242",
        CardholderName = "Cliente CRM",
        ExpirationDate = "12/39",
        Cvc = "123"
    };

    [Fact]
    public async Task CRM001_AcumulatesPointsOnDelivery_OnePointPerThousand_ExpiresIn12Months()
    {
        var productId = await Product(price: 5000m);
        var addressId = await Address();
        using var buyer = f.Http(await f.Login());

        await buyer.PostAsJsonAsync("/api/v1/assistant/cart", new AddCartRequest
        {
            RequestId = Guid.NewGuid(), ProductId = productId, Quantity = 2, AcknowledgesUnspecifiedSize = true
        });
        var placed = await buyer.PostAsJsonAsync("/api/v1/assistant/checkout", Payment(addressId));
        var order = (await placed.Content.ReadFromJsonAsync<OrderView>())!;

        using var staff = f.Http(await f.Login("logistica@ameli.test"));
        await staff.PostAsJsonAsync($"/api/v1/assistant/staff/orders/{order.Id}/prepare", new { });
        await staff.PutAsJsonAsync($"/api/v1/assistant/staff/orders/{order.Id}/packing", new PackingRequest
        {
            Items = order.Items.Select(i => new OrderLineQuantity { ItemId = i.Id, Quantity = i.Quantity }).ToArray()
        });
        await staff.PostAsJsonAsync($"/api/v1/assistant/staff/orders/{order.Id}/dispatch", new DispatchRequest { Carrier = "Correos", TrackingNumber = "CRM-TRK-1" });

        var deliveredAt = f.Clock.GetUtcNow();
        var delivered = await staff.PostAsJsonAsync($"/api/v1/assistant/staff/orders/{order.Id}/deliver", new DeliveryRequest
        {
            DeliveredAtUtc = deliveredAt,
            ReceiptReference = "REC-CRM-1",
            CarrierConfirmation = "POD-CRM-1",
            Items = order.Items.Select(i => new OrderLineQuantity { ItemId = i.Id, Quantity = i.Quantity }).ToArray()
        });
        Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);

        var loyalty = await buyer.GetFromJsonAsync<LoyaltySummaryView>("/api/v1/assistant/loyalty");
        Assert.NotNull(loyalty);
        Assert.Equal(10, loyalty!.AvailablePoints);
        Assert.Equal(10000m, loyalty.AvailableAmount);
        Assert.NotNull(loyalty.NextExpirationAtUtc);
        Assert.True(loyalty.NextExpirationAtUtc!.Value >= deliveredAt.AddMonths(12).AddMinutes(-1));

        var saved = await f.Db(db => db.Orders.AsNoTracking().SingleAsync(x => x.Id == order.Id));
        Assert.Equal(10, saved.EarnedPoints);
        Assert.NotNull(saved.PointsExpireAtUtc);
    }

    [Fact]
    public async Task CRM002_RedeemsAllAvailablePointsInCheckout_AndRefundsOnCancellation()
    {
        var productId = await Product(price: 5000m);
        var addressId = await Address();
        using var buyer = f.Http(await f.Login());

        await f.Db(async db =>
        {
            var sourceOrder = new CustomerOrder
            {
                OwnerUserId = f.Client,
                CheckoutRequestId = Guid.NewGuid(),
                Number = "AML-CRM-SOURCE",
                Status = OrderStatuses.Delivered,
                CreatedAtUtc = f.Clock.GetUtcNow().AddDays(-10),
                UpdatedAtUtc = f.Clock.GetUtcNow().AddDays(-10),
                Total = 1000m,
                Subtotal = 1000m,
                Discount = 0,
                Tax = 0,
                PaymentMode = "Demo",
                Channel = SalesChannels.Web,
                PaymentReference = "SRC-1",
                DeliverySnapshot = "Origen",
                PaymentStatus = "Pagado",
                PointsEnabled = true,
                RatingEnabled = true
            };
            db.Orders.Add(sourceOrder);
            db.LoyaltyPointLots.Add(new LoyaltyPointLot
            {
                OwnerUserId = f.Client,
                SourceOrderId = sourceOrder.Id,
                GrantedPoints = 7,
                RemainingPoints = 7,
                GrantedAtUtc = f.Clock.GetUtcNow().AddDays(-1),
                ExpiresAtUtc = f.Clock.GetUtcNow().AddMonths(6)
            });
            await db.SaveChangesAsync();
        });

        await buyer.PostAsJsonAsync("/api/v1/assistant/cart", new AddCartRequest
        {
            RequestId = Guid.NewGuid(), ProductId = productId, Quantity = 2, AcknowledgesUnspecifiedSize = true
        });

        var checkout = Payment(addressId);
        checkout.RedeemPoints = true;
        var placed = await buyer.PostAsJsonAsync("/api/v1/assistant/checkout", checkout);
        Assert.Equal(HttpStatusCode.OK, placed.StatusCode);
        var order = (await placed.Content.ReadFromJsonAsync<OrderView>())!;

        Assert.Equal(3000m, order.Total);
        Assert.Equal(7, order.RedeemedPoints);
        Assert.Equal(7000m, order.RedeemedAmount);

        Assert.Equal(0, await f.Db(db => db.LoyaltyPointLots.Where(x => x.OwnerUserId == f.Client).SumAsync(x => x.RemainingPoints)));

        using var staff = f.Http(await f.Login("logistica@ameli.test"));
        var cancel = await staff.PutAsJsonAsync($"/api/v1/assistant/staff/orders/{order.Id}", new OrderUpdateRequest { Status = OrderStatuses.Cancelled });
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        Assert.Equal(7, await f.Db(db => db.LoyaltyPointLots.Where(x => x.OwnerUserId == f.Client).SumAsync(x => x.RemainingPoints)));
        Assert.True(await f.Db(db => db.LoyaltyRedemptions.AnyAsync(x => x.OrderId == order.Id && x.RefundedAtUtc != null)));
    }

    [Fact]
    public async Task CRM003_NotificationPreferencesAllowPromotionalEmailToggleOnly()
    {
        using var buyer = f.Http(await f.Login());
        var initial = await buyer.GetFromJsonAsync<NotificationPreferencesView>("/api/v1/customer/notification-preferences");
        Assert.NotNull(initial);

        var disabled = await buyer.PutAsJsonAsync("/api/v1/customer/notification-preferences", new NotificationPreferencesRequest { PromoEmailEnabled = false });
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        var disabledView = (await disabled.Content.ReadFromJsonAsync<NotificationPreferencesView>())!;
        Assert.False(disabledView.PromoEmailEnabled);

        var enabled = await buyer.PutAsJsonAsync("/api/v1/customer/notification-preferences", new NotificationPreferencesRequest { PromoEmailEnabled = true });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        var enabledView = (await enabled.Content.ReadFromJsonAsync<NotificationPreferencesView>())!;
        Assert.True(enabledView.PromoEmailEnabled);

        Assert.True(await f.Db(db => db.Users.Where(u => u.Id == f.Client).Select(u => u.PromoEmailEnabled).SingleAsync()));
    }
}
