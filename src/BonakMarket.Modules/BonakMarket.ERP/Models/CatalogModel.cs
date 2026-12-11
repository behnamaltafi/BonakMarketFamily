using System.ComponentModel.DataAnnotations;
using BonakMarket.ERP.Domain;
using BonakMarket.Web.Modelling;

namespace BonakMarket.ERP.Models;

public sealed record CatalogModel(int ConnectionId, int Skip, IReadOnlyList<ErpCatalogProduct> Rows, IReadOnlyList<ProductTemplateOption> Templates);
