using System.Text;
using Levante.AuditMesh.Application.Workers;

namespace Levante.AuditMesh.Infrastructure.Artifacts;

public sealed class StorageMark(ArtifactOptions options) : IStorageMark
{
    public const string FileName = ".installation";

    public async Task<Guid> ReadOrCreateAsync(CancellationToken ct)
    {
        var file = Path.Combine(options.Directory, FileName);
        Directory.CreateDirectory(options.Directory);
        try
        {
            // Only one process can create it. A move would not do: it checks first and replaces a file that appeared in between.
            await using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(Guid.NewGuid().ToString()), ct);
        }
        catch (IOException) when (File.Exists(file))
        {
            // The usual case.
        }

        for (var attempt = 0; ; attempt++)
        {
            if (Guid.TryParse(await File.ReadAllTextAsync(file, ct), out var mark))
            {
                return mark;
            }

            // Whoever creates it may not have written it yet.
            await Task.Delay(attempt < 10 ? TimeSpan.FromMilliseconds(100) : throw new IOException("The mark of the evidence files is damaged."), ct);
        }
    }
}
