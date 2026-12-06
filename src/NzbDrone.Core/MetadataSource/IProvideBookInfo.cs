using System;
using System.Collections.Generic;
using NzbDrone.Core.Books;

namespace NzbDrone.Core.MetadataSource
{
    public interface IProvideBookInfo
    {
        // metadataSource pins the lookup to a specific provider, same as
        // IProvideAuthorInfo.GetAuthorInfo - pass null/empty to fall back to legacy behavior.
        //
        // editionId is an edition the caller already knows belongs to this work, such as the one a
        // search result offered. It is only used when the metadata proxy is down and Goodreads has
        // to be asked directly, because Goodreads' own API looks books up by edition, not by work.
        Tuple<string, Book, List<AuthorMetadata>> GetBookInfo(string id, string metadataSource = null, string editionId = null);
    }
}
