#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Local request-only preview and a fingerprint of its exact source, route version and quantities.</summary>
public sealed record ErpNativeOrderPreview(ErpOrderRequest Request, string Fingerprint);
