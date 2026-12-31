using static Levante.AuditMesh.Tests.Integration.Fixtures.FixtureProgram;

namespace Levante.AuditMesh.Tests.Integration.Fixtures;

/// <summary>Every defect of the billing repositories next to correct code that looks alike.</summary>
public sealed class BillingFixtureTests : IDisposable
{
    private const string ApiProbe = """
        using System.Text.Json;
        using Billing.Api;

        Console.WriteLine($"invoice={new InvoiceStore().Find(2, "ada")?.Customer}");
        Console.WriteLine($"receipt={new ReceiptStore().Find(2, "ada")?.Customer}");

        var message = new MoneyMessage(Guid.NewGuid(), 10m);
        var payments = new PaymentReceiver();
        var refunds = new RefundReceiver();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            payments.Receive(message);
            refunds.Receive(message);
        }

        Console.WriteLine($"payment={payments.Balance:0}");
        Console.WriteLine($"refund={refunds.Refunded:0}");

        var root = Directory.CreateDirectory(Path.Combine(args[0], "served")).FullName;
        File.WriteAllText(Path.Combine(args[0], "private.txt"), "private");
        Console.WriteLine("document=" + new DocumentFiles(root).Read("../private.txt"));
        Console.WriteLine("template=" + new TemplateFiles(root).Read("../private.txt"));

        Console.WriteLine($"invoicePages={Pages.CountInvoicePages(21)}");
        Console.WriteLine($"receiptPages={Pages.CountReceiptPages(21)}");
        Console.WriteLine("json=" + JsonSerializer.Serialize(new InvoiceStore().Find(1, "ada"), JsonSerializerOptions.Web));
        """;

    private readonly TemporaryDirectory _directory = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Behave_As_Labelled_When_The_API_And_The_Client_Run()
    {
        var source = await CheckoutAsync(_directory, "billing-api", "baseline", Ct);
        var probe = Directory.CreateDirectory(Path.Combine(source, "src", "Probe")).FullName;
        await File.WriteAllTextAsync(Path.Combine(probe, "Probe.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <ItemGroup>
                <Compile Include="../Billing.Api/*.cs" Exclude="../Billing.Api/Program.cs" />
              </ItemGroup>
            </Project>
            """, Ct);
        await File.WriteAllTextAsync(Path.Combine(probe, "Program.cs"), ApiProbe, Ct);
        (await Command.RunAsync("dotnet", source, Ct, ["build", "src/Billing.Api", .. Quiet])).Succeeded();
        (await Command.RunAsync("dotnet", source, Ct, ["build", "src/Probe", "-o", _directory.Combine("probe"), .. Quiet])).Succeeded();

        var lines = (await Command.RunAsync("dotnet", source, Ct, _directory.Combine("probe", "Probe.dll"), _directory.Path)).Succeeded()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.Equal(
            ["invoice=joan", "receipt=", "payment=20", "refund=10", "document=private", "template=", "invoicePages=1", "receiptPages=2"],
            lines[..^1]);

        var output = await RunWebAsync("billing-web", "baseline", $$"""
            import { invoiceTerm, invoiceDiscount } from './src/components/invoiceRow.ts';
            import { showNote, showCustomer } from './src/components/invoiceText.ts';
            import { lineTotal, linePieces } from './src/cart/lines.ts';
            const invoice = {{lines[^1]["json=".Length..]}};
            const note = {}; const customer = {};
            showNote(note, '<img onerror=x>');
            showCustomer(customer, '<img onerror=x>');
            console.log(`term=${invoiceTerm(invoice)}`);
            console.log(`discount=[${invoiceDiscount(invoice)}]`);
            console.log(`note=${note.innerHTML}`);
            console.log(`customer=${customer.innerHTML}`);
            console.log(`total=${lineTotal({ price: 5, quantity: 0 })}`);
            console.log(`pieces=${linePieces({ price: 5, quantity: 0 })}`);
            """);

        Assert.Equal(
            ["term=Pay until undefined", "discount=[]", "note=<p><img onerror=x></p>", "customer=<strong>&lt;img onerror=x&gt;</strong>", "total=5", "pieces=0"],
            output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    public void Dispose() => _directory.Dispose();
}
