namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Reconciles generated windows with persisted slots, preserving allocated capacity and history.</summary>
internal static class DeliverySlotReconciler
{
    internal static IReadOnlyList<DeliverySlot> Apply(
        IReadOnlyList<DeliverySlot> existing,
        IReadOnlyList<DeliverySlot> candidates)
    {
        var old = existing.ToDictionary(x => (x.StartUtc, x.EndUtc));
        var retained = candidates.Select(x => (x.StartUtc, x.EndUtc)).ToHashSet();
        var result = new List<DeliverySlot>();

        foreach (var slot in existing)
        {
            if (!retained.Contains((slot.StartUtc, slot.EndUtc)))
                slot.IsActive = false;
        }

        // An obsolete allocated window may overlap a replacement. Do not sell both
        // windows simultaneously. Existing allocations and snapshots remain valid.
        var obsoleteAllocated = existing.Where(x => x.AllocatedCount > 0 &&
            !retained.Contains((x.StartUtc, x.EndUtc))).ToList();

        foreach (var candidate in candidates)
        {
            bool overlaps = obsoleteAllocated.Any(x => x.StartUtc < candidate.EndUtc && candidate.StartUtc < x.EndUtc);
            if (old.TryGetValue((candidate.StartUtc, candidate.EndUtc), out var slot))
            {
                if (slot.AllocatedCount > candidate.Capacity)
                {
                    // Preserve existing allocations; no new sales until a later refresh
                    // can safely apply the lower capacity.
                    slot.IsActive = false;
                    continue;
                }

                slot.Capacity = candidate.Capacity;
                slot.IsActive = !overlaps;

                if (slot.IsActive)
                    result.Add(slot);
            }
            else if (!overlaps)
            {
                result.Add(candidate);
            }
        }

        return result;
    }
}
