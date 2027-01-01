using Levante.AuditMesh.Application.Sources;

namespace Levante.AuditMesh.Infrastructure.Sources;

/// <summary>
/// Every mirror has an empty file next to it. Its time says when the mirror was used last, and a lock on it says that the mirror is in use,
/// also by another process of this machine. The file stays when the mirror goes: a removed lock would protect nobody.
/// </summary>
public sealed class MirrorCache(SourceOptions options) : ISourceCache
{
    private const string LockSuffix = ".lock";

    private const int Attempts = 1200;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);
    private static readonly EnumerationOptions All = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };

    private readonly string _directory = Path.GetFullPath(options.CacheDirectory);

    /// <summary>The mirror cannot be removed before the result is disposed.</summary>
    internal static async Task<IDisposable> UseAsync(string mirror, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(mirror)!);
        var file = mirror + LockSuffix;
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (TryOpen(file, FileShare.ReadWrite) is { } held)
            {
                try
                {
                    File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
                    return held;
                }
                catch
                {
                    await held.DisposeAsync();
                    throw;
                }
            }

            // Somebody removes the mirror right now, which is one rename.
            await Task.Delay(Pause, ct);
        }

        throw new SourceException("The mirror of the repository is locked for too long.", retryable: true);
    }

    public SourceCacheState Measure(CancellationToken ct)
    {
        var mirrors = 0;
        var bytes = 0L;
        foreach (var directory in ListWorkspaces())
        {
            mirrors += directory.EnumerateDirectories("*.git").Count();
            foreach (var file in directory.EnumerateFiles("*", All))
            {
                ct.ThrowIfCancellationRequested();
                // A file of git can be gone again.
                bytes += file.Exists ? file.Length : 0;
            }
        }

        return new SourceCacheState(mirrors, bytes, FreeSpace.Measure(_directory));
    }

    public int RemoveUnused(DateTimeOffset before, CancellationToken ct)
    {
        var removed = 0;
        List<Exception> problems = [];
        foreach (var directory in ListWorkspaces())
        {
            foreach (var mirror in directory.GetDirectories("*.git"))
            {
                ct.ThrowIfCancellationRequested();
                Try(() => removed += RemoveUnused(mirror.FullName, before) ? 1 : 0);
            }

            // What is left of a removal or of a new mirror when a process was killed.
            foreach (var rest in directory.GetDirectories("*.git.*").Where(item => item.LastWriteTimeUtc < before.UtcDateTime))
            {
                Try(() => Delete(rest.FullName));
            }
        }

        // One directory that cannot be removed must not keep the others.
        return problems.Count == 0 ? removed : throw new IOException($"{problems.Count} directories of the mirrors cannot be removed.", problems[0]);

        void Try(Action remove)
        {
            try
            {
                remove();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add(exception);
            }
        }
    }

    private static bool RemoveUnused(string mirror, DateTimeOffset before)
    {
        var file = mirror + LockSuffix;
        var known = File.Exists(file);
        var gone = $"{mirror}.{Guid.NewGuid():N}";
        using (var held = TryOpen(file, FileShare.None))
        {
            // A mirror of an older version has no file yet: its time starts now.
            if (held is null || !known || File.GetLastWriteTimeUtc(file) >= before.UtcDateTime || !Directory.Exists(mirror))
            {
                return false;
            }

            Directory.Move(mirror, gone);
        }

        Delete(gone);
        return true;
    }

    private static void Delete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
            // Another process with the same cache was faster.
        }
    }

    /// <returns>Null: somebody has it in a way that excludes this one.</returns>
    private static FileStream? TryOpen(string file, FileShare share)
    {
        try
        {
            return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, share, bufferSize: 0);
        }
        catch (IOException) when (File.Exists(file))
        {
            return null;
        }
    }

    private IEnumerable<DirectoryInfo> ListWorkspaces() => Directory.Exists(_directory) ? new DirectoryInfo(_directory).EnumerateDirectories() : [];
}
