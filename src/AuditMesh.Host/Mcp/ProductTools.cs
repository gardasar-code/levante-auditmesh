using System.ComponentModel;
using Levante.AuditMesh.Application;
using ModelContextProtocol.Server;

namespace Levante.AuditMesh.Host.Mcp;

[McpServerToolType]
internal sealed class ProductTools
{
    [McpServerTool(Name = "get_product_info", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the name and version of this AuditMesh server.")]
    public static ProductInfo GetProductInfo() => ProductInfo.Current;
}
