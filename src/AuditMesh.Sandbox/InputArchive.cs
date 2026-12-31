using System.Formats.Tar;

namespace Levante.AuditMesh.Sandbox;

/// <param name="Path">Relative, with forward slashes.</param>
/// <param name="Content">Bytes of the file.</param>
public sealed record InputFile(string Path, ReadOnlyMemory<byte> Content);

/// <summary>Files for a sandbox. They travel as bytes: a path on the machine of the executor is never accepted.</summary>
public static class InputArchive
{
    public const int MaxFiles = 20_000;

    private const int MaxPathLength = 1024;
    private const UnixFileMode ReadOnlyFile = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    private const UnixFileMode ReadOnlyDirectory = ReadOnlyFile | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    public static async Task<MemoryStream> CreateAsync(IEnumerable<InputFile> files, CancellationToken ct)
    {
        var result = new MemoryStream();
        await using (var writer = new TarWriter(result, leaveOpen: true))
        {
            var directories = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in files)
            {
                await WriteAsync(writer, directories, file.Path, new MemoryStream(file.Content.ToArray(), writable: false), ct);
            }
        }

        result.Position = 0;
        return result;
    }

    /// <summary>Reads an archive of a caller and writes a new one: only plain files, only inside, only readable, not larger than allowed.</summary>
    /// <exception cref="InvalidDataException">The archive has something else.</exception>
    public static async Task<MemoryStream> RebuildAsync(Stream source, long maxBytes, CancellationToken ct)
    {
        var result = new MemoryStream();
        var left = maxBytes;
        await using (var reader = new TarReader(source, leaveOpen: true))
        await using (var writer = new TarWriter(result, leaveOpen: true))
        {
            var directories = new HashSet<string>(StringComparer.Ordinal);
            var files = new HashSet<string>(StringComparer.Ordinal);
            while (await reader.GetNextEntryAsync(copyData: false, ct) is { } entry)
            {
                // Directories are made again from the paths of the files.
                if (entry.EntryType == TarEntryType.Directory)
                {
                    continue;
                }

                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                {
                    throw new InvalidDataException("The archive may contain only files.");
                }

                if (!files.Add(entry.Name) || files.Count > MaxFiles)
                {
                    throw new InvalidDataException("The archive has a file twice or too many files.");
                }

                using var content = new MemoryStream();
                if (entry.DataStream is { } data)
                {
                    var buffer = new byte[81920];
                    // The declared length is not trusted: what was read is counted.
                    while (await data.ReadAsync(buffer, ct) is > 0 and var count)
                    {
                        left -= count;
                        if (left < 0)
                        {
                            throw new InvalidDataException("The archive is too large.");
                        }

                        content.Write(buffer, 0, count);
                    }
                }

                content.Position = 0;
                await WriteAsync(writer, directories, entry.Name, content, ct);
            }
        }

        result.Position = 0;
        return result;
    }

    private static async Task WriteAsync(TarWriter writer, HashSet<string> directories, string path, MemoryStream content, CancellationToken ct)
    {
        var parts = path.Split('/');
        if (path.Length > MaxPathLength || path.Contains('\\', StringComparison.Ordinal) || path.Any(char.IsControl) || parts.Any(static part => part is "" or "." or ".."))
        {
            throw new InvalidDataException("A path in the archive is not allowed.");
        }

        for (var depth = 1; depth < parts.Length; depth++)
        {
            var directory = string.Join('/', parts[..depth]);
            if (directories.Add(directory))
            {
                await writer.WriteEntryAsync(new PaxTarEntry(TarEntryType.Directory, directory) { Mode = ReadOnlyDirectory }, ct);
            }
        }

        await writer.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, path) { Mode = ReadOnlyFile, DataStream = content }, ct);
    }
}
