// Shop - an ordinary ASP.NET Core application. Nothing in it knows that it is being watched.
var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
builder.Services.AddSingleton<Catalog>().AddSingleton<Prices>();
var app = builder.Build();

app.MapGet("/search/{text}", (string text, string? country, Catalog catalog, Prices prices) =>
    catalog.Search(text).Take(5).Select(p => new Offer(p.Name, prices.For(p, country ?? "DE"), p.InStock > 0)));

app.Run();

/// <summary>What a visitor sees of a product: its price already holds the tax of their country.</summary>
/// <param name="Name">The product's name.</param>
/// <param name="Price">What the visitor pays.</param>
/// <param name="Available">Whether there is one in stock.</param>
record Offer(string Name, decimal Price, bool Available);

/// <summary>A product as the shop keeps it.</summary>
/// <param name="Name">The name that searches look at.</param>
/// <param name="Net">The price without tax.</param>
/// <param name="InStock">How many there are.</param>
record Product(string Name, decimal Net, int InStock);

/// <summary>The products, in memory. Search costs time in proportion to their number.</summary>
sealed class Catalog
{
    static readonly string[] Kinds = ["Green", "Black", "White", "Red", "Smoked", "Iced", "Mint", "Ginger"];
    static readonly string[] Goods = ["Tea", "Coffee", "Cocoa", "Honey", "Teapot", "Cup"];

    readonly List<Product> products =
        [.. from kind in Kinds from thing in Goods select new Product($"{kind} {thing}", 4 + kind.Length * 0.5m + thing.Length, (kind.Length * thing.Length) % 7)];

    /// <summary>The products whose name holds the text, best match first.</summary>
    /// <param name="text">What the visitor typed; upper and lower case are the same.</param>
    /// <returns>Matching products. They are worked out when somebody reads them, not before.</returns>
    public IEnumerable<Product> Search(string text) =>
        products.Select(p => (Product: p, Score: Score(p.Name, text))).Where(x => x.Score > 0).OrderByDescending(x => x.Score).ThenBy(x => x.Product.Name, StringComparer.Ordinal).Select(x => x.Product);

    /// <summary>How well a name fits the text: a whole word is worth more than a part of one.</summary>
    /// <param name="name">The product's name.</param>
    /// <param name="text">What the visitor typed.</param>
    /// <returns>1 to 4, or 0 when the text is not in the name.</returns>
    static int Score(string name, string text)
    {
        int at = name.IndexOf(text, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return 0;
        bool starts = at == 0 || name[at - 1] == ' ', ends = at + text.Length == name.Length || name[at + text.Length] == ' ';
        return 1 + (starts ? 2 : 0) + (ends ? 1 : 0);
    }
}

/// <summary>Turns net prices into what a visitor pays.</summary>
sealed class Prices
{
    static readonly Dictionary<string, decimal> Tax = new() { ["DE"] = 0.07m, ["FR"] = 0.055m, ["IL"] = 0.18m, ["GB"] = 0m };

    /// <summary>The price with tax, rounded to cents.</summary>
    /// <param name="product">The product to price.</param>
    /// <param name="country">Two letters. An unknown country pays no tax here, which a real shop would refuse.</param>
    /// <returns>The amount to show.</returns>
    public decimal For(Product product, string country) => Math.Round(product.Net * (1 + Tax.GetValueOrDefault(country)), 2);
}
