using System.Text.Json;
using static Levante.AuditMesh.Tests.Integration.Fixtures.FixtureProgram;

namespace Levante.AuditMesh.Tests.Integration.Fixtures;

public sealed class WebFixtureTests
{
    [Theory]
    [InlineData("baseline", "baseline", "#1 ADA: 42.50")]
    [InlineData("guest-orders", "baseline", "TypeError")]
    [InlineData("guest-orders", "guest-orders", "#2 GUEST: 10.00")]
    public async Task Should_Break_The_Client_Only_When_The_API_Changed_First(string api, string web, string expected)
    {
        var order = (await RunApiAsync(api)).Split('\n').Single(static line => line.StartsWith("order=", StringComparison.Ordinal))[6..];

        var output = await RunWebAsync(web, $$"""
            import { orderCard } from './src/components/orderCard.ts';
            import { orderBadge } from './src/components/orderBadge.ts';
            const order = JSON.parse({{JsonSerializer.Serialize(order)}});
            console.log('badge=' + orderBadge(order));
            try { console.log(orderCard(order)); } catch (error) { console.log(error.name); }
            """);

        Assert.Contains("badge=", output, StringComparison.Ordinal);
        Assert.Contains(expected, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Show_An_Old_Answer_Only_Without_The_Generation_When_Answers_Change_Places()
    {
        var output = await RunWebAsync("baseline", """
            import { OrderSearch } from './src/search/orderSearch.ts';
            import { CustomerSearch } from './src/search/customerSearch.ts';
            for (const Search of [OrderSearch, CustomerSearch]) {
              const waiting = {};
              const search = new Search((text) => new Promise((resolve) => { waiting[text] = () => resolve([text]); }));
              const first = search.search('first');
              const second = search.search('second');
              waiting.second();
              await second;
              waiting.first();
              await first;
              console.log(`${Search.name}=${search.results}`);
            }
            """);

        Assert.Contains("OrderSearch=first", output, StringComparison.Ordinal);
        Assert.Contains("CustomerSearch=second", output, StringComparison.Ordinal);
    }
}
