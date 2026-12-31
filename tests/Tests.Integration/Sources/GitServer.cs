using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Levante.AuditMesh.Tests.Integration.Sources;

/// <summary>A git server with https and a private certificate. It gives out the files of a bare repository.</summary>
internal sealed class GitServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private GitServer(WebApplication app) => _app = app;

    public string Authority => new Uri(_app.Urls.Single()).Authority;

    /// <summary>Every request is answered with a redirect to this address.</summary>
    public string? RedirectTo { get; set; }

    public int Requests { get; private set; }

    /// <param name="root">Directory with bare repositories.</param>
    /// <param name="login">Expected "user:token".</param>
    /// <param name="certificateFile">Where to write the certificate for the client.</param>
    /// <param name="ct">Stops the start.</param>
    public static async Task<GitServer> StartAsync(string root, string login, string certificateFile, CancellationToken ct)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        await File.WriteAllTextAsync(certificateFile, created.ExportCertificatePem(), ct);
        var certificate = X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
        var app = builder.Build();
        var server = new GitServer(app);
        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(login));
        app.Run(async context =>
        {
            server.Requests++;
            var file = Path.Combine(root, context.Request.Path.Value!.TrimStart('/'));
            if (server.RedirectTo is { } target)
            {
                context.Response.Redirect(target + context.Request.Path);
            }
            else if (context.Request.Headers.Authorization != expected)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            }
            else if (File.Exists(file))
            {
                await context.Response.SendFileAsync(file, context.RequestAborted);
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        });
        await app.StartAsync(ct);
        return server;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
