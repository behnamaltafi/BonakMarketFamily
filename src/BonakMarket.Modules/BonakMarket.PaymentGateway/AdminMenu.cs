using BonakMarket.Collections;
using BonakMarket.Core.Content.Menus;
using BonakMarket.Core.Security;
using BonakMarket.Web.Rendering.Builders;

namespace BonakMarket.PaymentGateway;

/// <summary>One native admin entry for all online payment gateways.</summary>
public sealed class AdminMenu : IMenuProvider
{
    public string MenuName => "admin";
    public int Ordinal => 0;

    public void BuildMenu(TreeNode<MenuItem> rootNode)
    {
        rootNode.SelectNodeById("settings")?.Append(BuildItem());
        rootNode.SelectNodeById("modules")?.Append(BuildItem());
    }

    private static MenuItem BuildItem()
        => new MenuItem().ToBuilder()
            .Text("Online Payment Gateways")
            .ResKey("Plugins.PaymentGateway.Dashboard.Title")
            .Icon("list")
            .PermissionNames(Permissions.Configuration.PaymentMethod.Read)
            .Action("Configure", "PaymentGatewayAdmin", new { area = "Admin" })
            .AsItem();
}
