#nullable enable

namespace BonakMarket.Core.Messaging;

/// <summary>Stored customer choice and the current administrator ceiling.</summary>
public sealed record CustomerNotificationPreference(bool Enabled, bool AllowedByStorePolicy);
