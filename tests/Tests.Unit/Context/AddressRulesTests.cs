using System.Net;
using Levante.AuditMesh.Infrastructure.Context;

namespace Levante.AuditMesh.Tests.Unit.Context;

public sealed class AddressRulesTests
{
    [Theory]
    [InlineData("8.8.8.8", true, true)]
    [InlineData("2606:4700:4700::1111", true, true)]
    [InlineData("10.1.2.3", false, true)]
    [InlineData("172.31.255.1", false, true)]
    [InlineData("192.168.1.1", false, true)]
    [InlineData("100.64.0.1", false, true)]
    [InlineData("127.0.0.1", false, true)]
    [InlineData("::1", false, true)]
    [InlineData("::ffff:10.1.2.3", false, true)]
    [InlineData("fd00::1", false, true)]
    [InlineData("169.254.169.254", false, false)]
    [InlineData("::ffff:169.254.169.254", false, false)]
    [InlineData("64:ff9b::a9fe:a9fe", false, false)]
    [InlineData("2002:a9fe:a9fe::1", false, false)]
    [InlineData("fe80::1", false, false)]
    [InlineData("0.0.0.0", false, false)]
    [InlineData("::", false, false)]
    [InlineData("224.0.0.1", false, false)]
    public void Should_Keep_Inner_Networks_Closed_When_The_Host_Is_Not_Approved_For_Them(string address, bool publicHost, bool privateHost) =>
        Assert.Equal((publicHost, privateHost), (AddressRules.IsAllowed(IPAddress.Parse(address), false), AddressRules.IsAllowed(IPAddress.Parse(address), true)));
}
