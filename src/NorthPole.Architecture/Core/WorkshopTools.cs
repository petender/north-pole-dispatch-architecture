using System.Text.Json;

namespace SantaWorkshop;

public static class WorkshopTools
{
    public static string Execute(Elf elf, string arguments, Fulfillment order)
    {
        using var json = JsonDocument.Parse(arguments);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("Tool arguments must be an object.");
        var allowed = elf switch
        {
            Elf.Mailroom => new[] { "skuIds", "unavailableWishes" },
            Elf.Delivery => ["houseId"],
            _ => []
        };
        if (root.EnumerateObject().Any(p => !allowed.Contains(p.Name)))
            throw new InvalidOperationException("Unexpected tool argument.");
        switch (elf)
        {
            case Elf.Mailroom:
                if (order.Accepted) throw new InvalidOperationException("Letter is already accepted.");
                var ids = root.GetProperty("skuIds").EnumerateArray().Select(x => x.GetString()
                    ?? throw new InvalidOperationException("A SKU cannot be null.")).Distinct().ToArray();
                var unknown = root.GetProperty("unavailableWishes").EnumerateArray().ToArray();
                if (unknown.Length > 0) throw new InvalidOperationException("Unmatched wishes require clarification. Please use the demo catalogue.");
                if (ids.Length is < 1 or > 5 || ids.Any(id => !order.Stock.ContainsKey(id)))
                    throw new InvalidOperationException("Wishlist must contain 1-5 known toys.");
                order.Wishlist.AddRange(ids);
                order.Accepted = true;
                break;
            case Elf.Warehouse:
                if (!order.Accepted || order.Reserved) throw new InvalidOperationException("An accepted, unreserved wishlist is required.");
                var shortages = order.Wishlist.Where(id => order.Stock[id] < 1).ToArray();
                if (shortages.Length > 0) throw new InvalidOperationException($"Out of stock: {string.Join(", ", shortages)}. Nothing reserved.");
                foreach (var id in order.Wishlist) order.Stock[id]--;
                order.Reserved = true;
                break;
            case Elf.Wrapping:
                if (!order.Reserved || order.Wrapped) throw new InvalidOperationException("Reserved, unwrapped toys are required.");
                foreach (var id in order.Wishlist)
                {
                    var toy = WorkshopData.Toys.Single(t => t.Id == id);
                    order.Gifts.Add(new(id, $"{order.Id:N}:{order.Letter.HouseId}:{id}", toy.WeightKg));
                }
                order.Wrapped = true;
                break;
            case Elf.Sleigh:
                if (!order.Wrapped || order.Loaded) throw new InvalidOperationException("Wrapped, unloaded gifts are required.");
                var weight = order.Gifts.Sum(g => g.WeightKg);
                if (weight > WorkshopData.SleighCapacityKg)
                    throw new InvalidOperationException($"Sleigh overload: {weight} kg exceeds {WorkshopData.SleighCapacityKg} kg. Nothing loaded.");
                order.Loaded = true;
                break;
            case Elf.Delivery:
                var house = root.GetProperty("houseId").GetString();
                if (!order.Loaded || order.DeliveredHouseId is not null)
                    throw new InvalidOperationException("A loaded, undelivered manifest is required.");
                if (house != order.Letter.HouseId || !WorkshopData.Houses.Any(h => h.Id == house))
                    throw new InvalidOperationException("Destination mismatch. Delivery blocked.");
                if (order.Gifts.Count != order.Wishlist.Count ||
                    order.Gifts.Any(g => g.Label != $"{order.Id:N}:{house}:{g.SkuId}"))
                    throw new InvalidOperationException("Manifest labels do not match the trusted destination.");
                order.DeliveredHouseId = house;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(elf));
        }
        return JsonSerializer.Serialize(new
        {
            orderId = order.Id, order.Wishlist, order.Reserved, order.Gifts, order.Loaded,
            order.DeliveredHouseId, weightKg = order.Gifts.Sum(g => g.WeightKg),
            receipt = order.DeliveredHouseId is null ? null : $"DEMO-{order.Id:N}-{order.DeliveredHouseId}"
        });
    }
}
