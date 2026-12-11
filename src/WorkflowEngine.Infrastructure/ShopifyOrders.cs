using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WorkflowEngine.Core;

namespace WorkflowEngine.Infrastructure;

/// <summary>Verifies an order notification and turns it into an event of that connection (CA-100b).</summary>
public static class ShopifyOrders
{
    public static async Task<IncomingEvent?> VerifyAsync(ServiceRegistry registry, Guid connectionId, byte[] body,
        string? signature, string? topic, CancellationToken cancellation)
    {
        var connection = await registry.OpenAsync(connectionId.ToString(), cancellation);
        if (connection is not { Provider: "shopify", Credential: { } key } || signature == null || topic != "orders/create") return null;
        var expected = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), body));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(signature))) return null;
        try
        {
            if (JsonNode.Parse(body) is not JsonObject order || order["id"] is not { } id) return null;
            var items = (order["line_items"] as JsonArray ?? []).OfType<JsonObject>().Select(item => (JsonNode)new JsonObject
            {
                ["title"] = item["title"]?.DeepClone(), ["quantity"] = item["quantity"]?.DeepClone(), ["price"] = item["price"]?.DeepClone()
            });
            // The order ID is signed and the delivery headers are not, so it identifies the event.
            return new(connectionId.ToString(), id.ToString(), ServiceOperations.ShopifyOrder,
                new() { ["orderId"] = id.ToString(), ["items"] = new JsonArray(items.ToArray()) });
        }
        catch (JsonException) { return null; }
    }
}
