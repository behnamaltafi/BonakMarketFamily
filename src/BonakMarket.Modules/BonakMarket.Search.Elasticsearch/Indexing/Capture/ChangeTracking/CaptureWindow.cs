using System;
using BonakMarket.Search.Elasticsearch.Domain;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

// Only the coordinator writes checkpoint state. The same invariant is used by
// the read-side gate, including the idle state after an additive upgrade.
internal static class CaptureWindow
{
    internal static bool IsClosed(SearchCaptureCheckpoint checkpoint) =>
        !checkpoint.WindowThroughVersion.HasValue && checkpoint.WindowSourceKind == 0 &&
        checkpoint.WindowCursorVersion == 0 && checkpoint.WindowCursorRowId == 0;

    internal static bool IsValid(SearchCaptureCheckpoint checkpoint, long currentVersion)
    {
        if (checkpoint.CapturedThroughVersion < 0 || checkpoint.CapturedThroughVersion > currentVersion)
            return false;
        if (!checkpoint.WindowThroughVersion.HasValue)
            return IsClosed(checkpoint);

        long through = checkpoint.WindowThroughVersion.Value;
        return checkpoint.BootstrapComplete && checkpoint.BootstrapKind == 0 && checkpoint.BootstrapCursor == 0 &&
            through > checkpoint.CapturedThroughVersion && through <= currentVersion &&
            checkpoint.WindowSourceKind >= (int)CaptureSourceKind.Product &&
            checkpoint.WindowSourceKind <= (int)CaptureSourceKind.Store &&
            checkpoint.WindowCursorVersion >= checkpoint.CapturedThroughVersion &&
            checkpoint.WindowCursorVersion <= through &&
            (checkpoint.WindowCursorVersion == checkpoint.CapturedThroughVersion
                ? checkpoint.WindowCursorRowId == 0
                : checkpoint.WindowCursorRowId > 0);
    }

    internal static void Open(SearchCaptureCheckpoint checkpoint, long through)
    {
        if (!IsClosed(checkpoint) || !checkpoint.BootstrapComplete ||
            checkpoint.BootstrapKind != 0 || checkpoint.BootstrapCursor != 0 ||
            checkpoint.CapturedThroughVersion < 0 || through <= checkpoint.CapturedThroughVersion)
            throw new InvalidOperationException("The capture window cannot be opened.");

        checkpoint.WindowThroughVersion = through;
        checkpoint.WindowSourceKind = (int)CaptureSourceKind.Product;
        checkpoint.WindowCursorVersion = checkpoint.CapturedThroughVersion;
        checkpoint.WindowCursorRowId = 0;
    }

    internal static void Advance(SearchCaptureCheckpoint checkpoint, CaptureSourceChange last)
    {
        EnsureOpen(checkpoint);
        if (last.RowId <= 0 || last.Version <= checkpoint.CapturedThroughVersion ||
            last.Version > checkpoint.WindowThroughVersion.Value ||
            last.Version < checkpoint.WindowCursorVersion ||
            (last.Version == checkpoint.WindowCursorVersion && last.RowId <= checkpoint.WindowCursorRowId))
            throw new InvalidOperationException("The capture cursor cannot move backwards or outside the window.");

        checkpoint.WindowCursorVersion = last.Version;
        checkpoint.WindowCursorRowId = last.RowId;
    }

    internal static bool FinishSource(SearchCaptureCheckpoint checkpoint)
    {
        EnsureOpen(checkpoint);
        if (checkpoint.WindowSourceKind < (int)CaptureSourceKind.Store)
        {
            checkpoint.WindowSourceKind++;
            checkpoint.WindowCursorVersion = checkpoint.CapturedThroughVersion;
            checkpoint.WindowCursorRowId = 0;
            return false;
        }

        checkpoint.CapturedThroughVersion = checkpoint.WindowThroughVersion.Value;
        checkpoint.WindowThroughVersion = null;
        checkpoint.WindowSourceKind = 0;
        checkpoint.WindowCursorVersion = 0;
        checkpoint.WindowCursorRowId = 0;
        return true;
    }

    private static void EnsureOpen(SearchCaptureCheckpoint checkpoint)
    {
        if (!checkpoint.WindowThroughVersion.HasValue ||
            !IsValid(checkpoint, checkpoint.WindowThroughVersion.Value))
            throw new InvalidOperationException("The capture window is not open and valid.");
    }
}
