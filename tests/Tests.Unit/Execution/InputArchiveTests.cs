using System.Formats.Tar;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Tests.Unit.Execution;

public sealed class InputArchiveTests
{
    [Fact]
    public async Task Should_Keep_Only_Readable_Files_When_The_Archive_Is_Rebuilt()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var source = await ArchiveAsync(new PaxTarEntry(TarEntryType.RegularFile, "src/Order.cs")
        {
            Mode = UnixFileMode.SetUser | UnixFileMode.UserWrite | UnixFileMode.OtherExecute,
            Uid = 0,
            DataStream = new MemoryStream("class Order;"u8.ToArray()),
        });

        await using var result = await InputArchive.RebuildAsync(source, 1024, ct);

        await using var reader = new TarReader(result);
        var directory = await reader.GetNextEntryAsync(cancellationToken: ct);
        var file = await reader.GetNextEntryAsync(copyData: true, ct);
        Assert.Equal((TarEntryType.Directory, "src"), (directory!.EntryType, directory.Name.TrimEnd('/')));
        Assert.Equal((TarEntryType.RegularFile, "src/Order.cs"), (file!.EntryType, file.Name));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead, file.Mode);
        Assert.Equal("class Order;", await new StreamReader(file.DataStream!).ReadToEndAsync(ct));
        Assert.Null(await reader.GetNextEntryAsync(cancellationToken: ct));
    }

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("../outside")]
    [InlineData("src/../../outside")]
    [InlineData("src//Order.cs")]
    [InlineData("./Order.cs")]
    [InlineData("src\\..\\Order.cs")]
    [InlineData("line\nbreak")]
    public async Task Should_Refuse_The_Archive_When_A_Path_Leads_Outside_Or_Hides(string path)
    {
        await using var source = await ArchiveAsync(new PaxTarEntry(TarEntryType.RegularFile, path));

        await Assert.ThrowsAsync<InvalidDataException>(() => InputArchive.RebuildAsync(source, 1024, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(TarEntryType.SymbolicLink)]
    [InlineData(TarEntryType.HardLink)]
    [InlineData(TarEntryType.Fifo)]
    [InlineData(TarEntryType.BlockDevice)]
    [InlineData(TarEntryType.CharacterDevice)]
    public async Task Should_Refuse_The_Archive_When_It_Has_More_Than_Files(TarEntryType type)
    {
        var entry = new PaxTarEntry(type, "entry");
        if (type is TarEntryType.SymbolicLink or TarEntryType.HardLink)
        {
            entry.LinkName = "/etc/passwd";
        }

        await using var source = await ArchiveAsync(entry);

        await Assert.ThrowsAsync<InvalidDataException>(() => InputArchive.RebuildAsync(source, 1024, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Should_Refuse_The_Archive_When_All_Files_Together_Are_Too_Large()
    {
        await using var source = await ArchiveAsync(File("a", 600), File("b", 600));

        await Assert.ThrowsAsync<InvalidDataException>(() => InputArchive.RebuildAsync(source, 1024, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Should_Refuse_The_Archive_When_A_File_Comes_Twice()
    {
        await using var source = await ArchiveAsync(File("a", 1), File("a", 1));

        await Assert.ThrowsAsync<InvalidDataException>(() => InputArchive.RebuildAsync(source, 1024, TestContext.Current.CancellationToken));
    }

    private static PaxTarEntry File(string path, int length) => new(TarEntryType.RegularFile, path) { DataStream = new MemoryStream(new byte[length]) };

    private static async Task<MemoryStream> ArchiveAsync(params PaxTarEntry[] entries)
    {
        var result = new MemoryStream();
        await using (var writer = new TarWriter(result, leaveOpen: true))
        {
            foreach (var entry in entries)
            {
                await writer.WriteEntryAsync(entry, TestContext.Current.CancellationToken);
            }
        }

        result.Position = 0;
        return result;
    }
}
