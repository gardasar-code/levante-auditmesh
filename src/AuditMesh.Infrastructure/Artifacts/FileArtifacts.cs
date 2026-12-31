using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Infrastructure.Artifacts;

public sealed record ArtifactOptions
{
    /// <summary>Belongs to the backup together with the database.</summary>
    public string Directory { get; init; } = Path.Combine(Path.GetTempPath(), "auditmesh-artifacts");
}

public sealed class FileArtifacts(ArtifactOptions options) : IArtifactFiles
{
    public async Task WriteAsync(WorkspaceId workspace, string sha256, ReadOnlyMemory<byte> content, CancellationToken ct)
    {
        var file = Locate(workspace, sha256);
        // A damaged file is written again.
        if (File.Exists(file) && new FileInfo(file).Length == content.Length)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // A reader never sees half of a file.
        var temporary = $"{file}.{Guid.NewGuid():N}";
        await File.WriteAllBytesAsync(temporary, content, ct);
        File.Move(temporary, file, overwrite: true);
    }

    public async Task<byte[]?> ReadAsync(WorkspaceId workspace, string sha256, CancellationToken ct)
    {
        var file = Locate(workspace, sha256);
        return File.Exists(file) ? await File.ReadAllBytesAsync(file, ct) : null;
    }

    public long? MeasureFreeSpace()
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(options.Directory)).AvailableFreeSpace;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private string Locate(WorkspaceId workspace, string sha256) => sha256.Length == 64 && sha256.All(char.IsAsciiHexDigitLower)
        ? Path.Combine(options.Directory, workspace.Value, sha256[..2], sha256)
        : throw new ArgumentException("Not a SHA-256 in lowercase.", nameof(sha256));
}
