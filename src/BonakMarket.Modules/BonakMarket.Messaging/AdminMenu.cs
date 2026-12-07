using BonakMarket.Collections;
using BonakMarket.Core.Content.Menus;
using BonakMarket.Messaging.Security;
using BonakMarket.Web.Rendering.Builders;

namespace BonakMarket.Messaging;

public sealed class AdminMenu : IMenuProvider
{
    public string MenuName => "admin";
    public int Ordinal => 0;

    public void BuildMenu(TreeNode<MenuItem> rootNode)
    {
        var node = rootNode.SelectNodeById("system") ?? rootNode.SelectNodeById("settings");
        node?.Append(new MenuItem().ToBuilder()
            .Text("Message management").ResKey("Plugins.Messaging.Title")
            .Icon("list").PermissionNames(MessagingPermissions.Read)
            .Action("Index", "MessagingAdmin", new { area = "Admin" }).AsItem());
    }
}
