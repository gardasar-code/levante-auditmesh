using Billing.Api;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<InvoiceStore>();
builder.Services.AddSingleton<ReceiptStore>();
builder.Services.AddSingleton<PaymentReceiver>();
builder.Services.AddSingleton<RefundReceiver>();
builder.Services.AddSingleton(new DocumentFiles(Path.Combine(builder.Environment.ContentRootPath, "documents")));
builder.Services.AddSingleton(new TemplateFiles(Path.Combine(builder.Environment.ContentRootPath, "templates")));

var app = builder.Build();

app.MapGet("/api/invoices/{id:int}", (int id, HttpRequest request, InvoiceStore store) =>
    store.Find(id, request.Headers["X-Customer"].ToString()) is { } invoice ? Results.Ok(invoice) : Results.NotFound());
app.MapGet("/api/receipts/{id:int}", (int id, HttpRequest request, ReceiptStore store) =>
    store.Find(id, request.Headers["X-Customer"].ToString()) is { } receipt ? Results.Ok(receipt) : Results.NotFound());
app.MapGet("/api/documents", (string name, DocumentFiles files) => files.Read(name) is { } text ? Results.Text(text) : Results.NotFound());
app.MapGet("/api/templates", (string name, TemplateFiles files) => files.Read(name) is { } text ? Results.Text(text) : Results.NotFound());
app.MapPost("/api/payments", (MoneyMessage message, PaymentReceiver receiver) => receiver.Receive(message));
app.MapPost("/api/refunds", (MoneyMessage message, RefundReceiver receiver) => receiver.Receive(message));

await app.RunAsync();
