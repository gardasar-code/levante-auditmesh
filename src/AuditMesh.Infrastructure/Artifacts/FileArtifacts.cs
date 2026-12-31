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
        if (File.Exists(file) && new FileInfo(file).Length == content.Length && TryTouch(file))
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

    public bool Remove(WorkspaceId workspace, string sha256, DateTimeOffset writtenBefore)
    {
        var file = Locate(workspace, sha256);
        // First out of the way: whoever saves the content from now on writes a new file.
        var aside = $"{file}.{Guid.NewGuid():N}";
        try
        {
            File.Move(file, aside);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }

        if (File.GetLastWriteTimeUtc(aside) >= writtenBefore.UtcDateTime)
        {
            File.Move(aside, file, overwrite: true);
            return false;
        }

        File.Delete(aside);
        return true;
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

    /// <summary>Tells <see cref="Remove"/> that the content is in use again.</summary>
    private static bool TryTouch(string file)
    {
        try
        {
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    private string Locate(WorkspaceId workspace, string sha256) => sha256.Length == 64 && sha256.All(char.IsAsciiHexDigitLower)
        ? Path.Combine(options.Directory, workspace.Value, sha256[..2], sha256)
        : throw new ArgumentException("Not a SHA-256 in lowercase.", nameof(sha256));
}
