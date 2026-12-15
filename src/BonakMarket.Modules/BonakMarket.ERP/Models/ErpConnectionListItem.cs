using System.ComponentModel.DataAnnotations;
using BonakMarket.ERP.Domain;
using BonakMarket.Web.Modelling;

namespace BonakMarket.ERP.Models;

public sealed record ErpConnectionListItem(int Id, string CompanyCode, string Code, string Name, string Provider, bool Enabled, string SourceCode);
