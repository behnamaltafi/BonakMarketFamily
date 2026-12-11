using System.ComponentModel.DataAnnotations;
using BonakMarket.ERP.Domain;
using BonakMarket.Web.Modelling;

namespace BonakMarket.ERP.Models;

public sealed record OperationsModel(IReadOnlyList<ErpOperationConfiguration> Routes, IReadOnlyList<ErpConnectionListItem> Connections, string[] Operations);
