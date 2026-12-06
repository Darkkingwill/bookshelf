using System;
using System.Collections.Generic;

namespace NzbDrone.Core.MetadataSource.Providers
{
    // Books and authors that come from a metadata provider rather than Goodreads are stored under
    // "{providerKey}:{id}" and "{providerKey}:author:{id}", so an id always says who can answer for it.
    // A bare number is a Goodreads id.
    public static class ProviderForeignId
    {
        private const string AuthorPrefix = "author:";

        private static readonly HashSet<string> KnownProviderKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "googlebooks", "openlibrary", "audible", "hardcover", "rreadingglasses"
        };

        public static string ForBook(string providerKey, string id)
        {
            return $"{providerKey}:{id}";
        }

        // Not every provider gives its authors an id, so fall back to one made from the name.
        public static string ForAuthor(string providerKey, string id, string name)
        {
            return $"{providerKey}:{AuthorPrefix}{(string.IsNullOrWhiteSpace(id) ? name.ToLowerInvariant().Replace(" ", "-") : id)}";
        }

        public static bool IsProviderId(string foreignId)
        {
            return TryParse(foreignId, out _, out _);
        }

        public static bool TryParse(string foreignId, out string providerKey, out string rawId)
        {
            providerKey = null;
            rawId = null;

            var idx = foreignId?.IndexOf(':') ?? -1;
            if (idx <= 0 || !KnownProviderKeys.Contains(foreignId.Substring(0, idx)))
            {
                return false;
            }

            providerKey = foreignId.Substring(0, idx);
            rawId = foreignId.Substring(idx + 1);

            return true;
        }

        public static bool TryParseAuthor(string foreignId, out string providerKey, out string rawId)
        {
            if (!TryParse(foreignId, out providerKey, out rawId))
            {
                return false;
            }

            if (rawId.StartsWith(AuthorPrefix, StringComparison.OrdinalIgnoreCase))
            {
                rawId = rawId.Substring(AuthorPrefix.Length);
            }

            return true;
        }
    }
}
