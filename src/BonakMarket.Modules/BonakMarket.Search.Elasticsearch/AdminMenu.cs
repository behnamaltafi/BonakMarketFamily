using BonakMarket.Collections;
using BonakMarket.Core.Content.Menus;
using BonakMarket.Search.Elasticsearch.Security;
using BonakMarket.Web.Rendering.Builders;

namespace BonakMarket.Search.Elasticsearch;

/// <summary>Adds the permission-protected search administration entry.</summary>
public sealed class AdminMenu : IMenuProvider
{
    public string MenuName => "admin";
    public int Ordinal => 0;

    public void BuildMenu(TreeNode<MenuItem> rootNode)
    {
        var node = rootNode.SelectNodeById("system") ?? rootNode.SelectNodeById("settings");
        node?.Append(new MenuItem().ToBuilder()
            .Text("Search management").ResKey("Plugins.Search.Elasticsearch.Title")
            .Icon("search").PermissionNames(ElasticsearchPermissions.Read)
            .Action("Index", "ElasticsearchAdmin", new { area = "Admin" }).AsItem());
    }
}
