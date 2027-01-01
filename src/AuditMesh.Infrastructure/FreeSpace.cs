namespace Levante.AuditMesh.Infrastructure;

internal static class FreeSpace
{
    /// <returns>Free bytes of the disk with the directory. Null: not known.</returns>
    public static long? Measure(string directory)
    {
        try
        {
            // The directory is made with the first file in it.
            var existing = new DirectoryInfo(Path.GetFullPath(directory));
            while (!existing.Exists && existing.Parent is { } parent)
            {
                existing = parent;
            }

            return new DriveInfo(existing.FullName).AvailableFreeSpace;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
