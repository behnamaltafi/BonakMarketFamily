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
        var node = rootNode.SelectNodeById("settings") ?? rootNode.SelectNodeById("modules");
        node?.Append(BuildItem());
    }

    private static MenuItem BuildItem()
        => new MenuItem().ToBuilder()
            .Text("Online Payment Gateways")
            .ResKey("Plugins.PaymentGateway.Dashboard.Title")
            .Icon("creditcard")
            .PermissionNames(Permissions.Configuration.PaymentMethod.Read)
            .Action("Index", "PaymentGatewayAdmin", new { area = "Admin" })
            .AsItem();
}
