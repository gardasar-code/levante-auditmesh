using Levante.AuditMesh.Infrastructure.Symbols;

namespace Levante.AuditMesh.Tests.Unit.Agents;

public sealed class SymbolReaderTests
{
    private const string Code =
        """
        namespace Shop;

        public class Stock
        {
            private int _count;

            public int Count => _count;

            public bool Take()
            {
                return true;
            }

            class Take2 { void Take() { } }
        }
        """;

    [Theory]
    [InlineData("Stock.Take", 9, 12, "Shop.Stock.Take")]
    [InlineData("Take", 11, 11, "Shop.Stock.Take")]
    [InlineData("Shop.Stock", 3, 3, "Shop.Stock")]
    [InlineData("Stock.Count", 7, 7, "Shop.Stock.Count")]
    [InlineData("Stock._count", 5, 5, "Shop.Stock._count")]
    [InlineData("Take2.Take", 14, 14, "Shop.Stock.Take2.Take")]
    [InlineData("Stock.Take", 5, 5, null)]
    [InlineData("Stock.Count", 11, 11, null)]
    [InlineData("Order.Take", 9, 12, null)]
    public void Should_Give_The_Full_Name_When_The_Symbol_Is_At_The_Lines(string symbol, int start, int end, string? expected) =>
        Assert.Equal(expected, new SymbolReader().Find("Stock.cs", Code, symbol, start, end));

    [Fact]
    public void Should_Answer_When_The_Code_Is_Broken_Or_Not_CSharp()
    {
        Assert.Null(new SymbolReader().Find("Stock.cs", "class { ((", "Stock", 1, 1));
        Assert.Equal("search", new SymbolReader().Find("a.ts", "function search() {}", "search", 1, 1));
    }
}
