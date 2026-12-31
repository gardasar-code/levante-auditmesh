using Orders.Api;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddSingleton<StockCounter>();
builder.Services.AddSingleton<ReservationCounter>();
builder.Services.AddSingleton<OrderExporter>();

var app = builder.Build();
await app.Services.GetRequiredService<OrderStore>().WarmUpAsync();

app.MapGet("/api/orders/{id:int}", (int id, OrderStore store) =>
    store.Find(id) is { } order ? Results.Ok(order) : Results.NotFound());
app.MapPost("/api/stock/take", (StockCounter stock) => stock.TryTake() ? Results.NoContent() : Results.Conflict());
app.MapPost("/api/reservations", (ReservationCounter counter) => counter.TryReserve() ? Results.NoContent() : Results.Conflict());
app.MapGet("/api/orders/export", (OrderExporter exporter, CancellationToken ct) => exporter.ExportAsync(ct));

await app.RunAsync();
