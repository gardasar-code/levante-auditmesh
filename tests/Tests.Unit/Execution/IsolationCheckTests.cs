using Levante.AuditMesh.Executor;

namespace Levante.AuditMesh.Tests.Unit.Execution;

/// <summary>The files of the kernel as they look inside a container, one of them wrong at a time.</summary>
public sealed class IsolationCheckTests : IDisposable
{
    private const string RouteHeader = "Iface\tDestination\tGateway\tFlags\n";

    private static readonly Dictionary<string, string> Isolated = new()
    {
        ["proc/self/status"] = "Uid:\t65532\t65532\t65532\t65532\nCapInh:\t0000\nCapPrm:\t0000\nCapEff:\t0000\nCapBnd:\t0000\nCapAmb:\t0000\nNoNewPrivs:\t1\nSeccomp:\t2\n",
        ["sys/fs/cgroup/memory.max"] = "268435456\n",
        ["sys/fs/cgroup/memory.swap.max"] = "0\n",
        ["sys/fs/cgroup/pids.max"] = "256\n",
        ["sys/fs/cgroup/cpu.max"] = "100000 100000\n",
        ["input/check.txt"] = "readable",
        ["proc/net/route"] = RouteHeader + "eth0\t0061A8C0\t00000000\t0001\n",
        ["proc/net/ipv6_route"] = "00000000000000000000000000000000 00 00000000000000000000000000000000 00 00000000000000000000000000000000 ffffffff 00000001 00000000 00200200 lo\n",
        ["proc/self/mountinfo"] = "1 0 0:1 / / ro,relatime - overlay overlay rw\n2 1 0:2 / /input ro - ext4 /dev/vda rw\n3 1 0:3 / /sys/fs/cgroup ro - cgroup2 cgroup rw\n4 1 0:4 / /tmp rw - tmpfs tmpfs rw\n",
    };

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("auditmesh-");

    [Theory]
    [InlineData("proc/self/status", "65532\t65532\t65532\t65532", "0\t0\t0\t0", "root")]
    [InlineData("proc/self/status", "CapBnd:\t0000", "CapBnd:\t0400", "capabilities")]
    [InlineData("proc/self/status", "NoNewPrivs:\t1", "NoNewPrivs:\t0", "gain privileges")]
    [InlineData("proc/self/status", "Seccomp:\t2", "Seccomp:\t0", "not filtered")]
    [InlineData("sys/fs/cgroup/memory.max", "268435456", "max", "memory.max")]
    [InlineData("sys/fs/cgroup/memory.swap.max", "0", "max", "memory.swap.max")]
    [InlineData("sys/fs/cgroup/pids.max", "256", "max", "pids.max")]
    [InlineData("sys/fs/cgroup/cpu.max", "100000 ", "max ", "cpu.max")]
    [InlineData("input/check.txt", "readable", "", "input")]
    [InlineData("proc/self/mountinfo", "/ / ro", "/ / rw", "/ is writable")]
    [InlineData("proc/self/mountinfo", "/input ro", "/input rw", "/input is writable")]
    [InlineData("proc/self/mountinfo", "/input ro", "/other ro", "/input is writable")]
    [InlineData("proc/net/route", "0061A8C0\t00000000", "00000000\t0161A8C0", "other networks.")]
    [InlineData("proc/net/route", RouteHeader, "", "other networks.")]
    [InlineData("proc/net/ipv6_route", " lo", " eth0", "over IPv6")]
    public void Should_Name_The_Problem_When_One_Thing_Is_Not_Isolated(string file, string text, string wrong, string problem)
    {
        var files = new Dictionary<string, string>(Isolated);
        files[file] = files[file].Replace(text, wrong, StringComparison.Ordinal);
        if (text == RouteHeader)
        {
            files[file] = "";
        }

        Assert.Contains(problem, Assert.Single(Problems(files)), StringComparison.Ordinal);
    }

    [Fact]
    public void Should_Find_Nothing_When_The_Container_Is_Isolated() => Assert.Empty(Problems(Isolated));

    public void Dispose() => _root.Delete(recursive: true);

    private List<string> Problems(Dictionary<string, string> files)
    {
        Write(files);
        return [.. IsolationCheck.Problems(_root.FullName)];
    }

    private void Write(Dictionary<string, string> files)
    {
        foreach (var (path, text) in files)
        {
            var file = Path.Combine(_root.FullName, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
    }
}
