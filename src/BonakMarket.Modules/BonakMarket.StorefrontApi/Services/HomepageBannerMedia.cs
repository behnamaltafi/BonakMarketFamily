using BonakMarket.Core.Content.Media;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Restricts app banners to explicitly public promotional images in the untracked native file album.</summary>
internal static class HomepageBannerMedia
{
    internal const string Directory = "file/homepage";

    internal static bool IsAllowed(string directory, string mimeType, bool deleted, bool hidden, bool transient)
        => !deleted && !hidden && !transient &&
            (string.Equals(directory, Directory, StringComparison.OrdinalIgnoreCase) ||
                directory?.StartsWith(Directory + "/", StringComparison.OrdinalIgnoreCase) == true) &&
            mimeType is "image/jpeg" or "image/png" or "image/webp" or "image/gif";

    internal static async Task<Dictionary<int, MediaFileInfo>> LoadAsync(IMediaService media,
        IEnumerable<int> ids, CancellationToken ct)
    {
        var selected = ids.Where(x => x > 0).Distinct().ToArray();
        if (selected.Length == 0)
        {
            return new();
        }

        ct.ThrowIfCancellationRequested();
        var files = await media.GetFilesByIdsAsync(selected, MediaLoadFlags.AsNoTracking);
        ct.ThrowIfCancellationRequested();
        return files.Where(x => IsAllowed(x.Directory, x.MimeType, x.Deleted, x.Hidden, x.IsTransient))
            .ToDictionary(x => x.Id);
    }
}
