using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Books;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MetadataSource.Providers;

namespace NzbDrone.Core.MetadataSource.BookInfo
{
    // Metadata sources other than the default one.
    public partial class BookInfoProxy
    {
        private Tuple<string, Book, List<AuthorMetadata>> GetBookInfoFromSource(string metadataSource, string foreignBookId, string editionId)
        {
            if (IsGoodreadsProxySource(metadataSource))
            {
                // Same Goodreads id space and the same proxy-first book lookup as "goodreads"; only the
                // tag it leaves on the author metadata differs, so the pin survives a refresh.
                var tuple = GetGoodreadsBookInfo(foreignBookId, editionId);

                foreach (var authorMetadata in tuple.Item3)
                {
                    authorMetadata.MetadataSource = GoodreadsProxySource;
                }

                return tuple;
            }

            if (metadataSource.Equals("goodreads", StringComparison.OrdinalIgnoreCase))
            {
                return GetGoodreadsBookInfo(foreignBookId, editionId);
            }

            // Any other tag reaching here (googlebooks/openlibrary/audible/rreadingglasses) means
            // the user manually re-pinned an author who still has an old bare legacy id under
            // that tag - resolved the same way as a fallback-provider add, keeping the existing
            // unprefixed id instead of synthesizing a new "provider:id" one, since this book
            // already exists locally under that bare id and refreshes must keep matching it.
            // Best-effort: these providers were never the origin of a bare legacy id, so this
            // will usually just fail cleanly rather than resolve.
            return GetBookInfoFromProvider(metadataSource, foreignBookId, foreignBookId);
        }

        // foreignBookId here is always a work id - the id space every caller of GetBookInfo
        // actually deals in (search results, PollBook, an author's synced book list). Try the
        // self-hosted rreading-glasses proxy first: its work/{id} route resolves a work to its
        // real editions correctly and is backed by a large pre-seeded cache, unlike
        // GoodreadsProxy.GetBookInfo, which only understands edition-level ids and hits real
        // goodreads.com directly under this app's own account - treating a work id as an
        // edition id there silently returns a wrong, unrelated book (two different id spaces
        // that happen to share numbers). Only fall back to hitting Goodreads directly if the
        // local proxy is unreachable; a clean "not found" from it is trusted as-is rather than
        // retried against the other id space.
        private Tuple<string, Book, List<AuthorMetadata>> GetGoodreadsBookInfo(string foreignBookId, string editionId)
        {
            Tuple<string, Book, List<AuthorMetadata>> tuple;

            try
            {
                tuple = PollBook(foreignBookId);
            }
            catch (BookNotFoundException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Local metadata proxy unreachable for work {0}, falling back to Goodreads directly", foreignBookId);

                tuple = GetGoodreadsBookInfoDirect(foreignBookId, editionId);
            }

            // Caller explicitly asked for goodreads, so tag it regardless of which path
            // resolved it - PollBook's own legacy mapping leaves this unset, since a bare id
            // there is otherwise source-agnostic, but downstream refreshes need this to keep
            // routing back here.
            foreach (var authorMetadata in tuple.Item3)
            {
                authorMetadata.MetadataSource = "goodreads";
            }

            return tuple;
        }

        // Goodreads' own API looks books up by EDITION id, but foreignBookId is a WORK id, and the
        // two numbering spaces overlap: asking it for the work id returns some unrelated book. So
        // ask for an edition the caller knows belongs to this work, and keep the answer only if
        // Goodreads says that edition really is part of this work. Without such an edition there
        // is no safe way to ask.
        //
        // This never reports "not found": the proxy being down says nothing about whether the book
        // still exists, and a refresh deletes books it is told are gone.
        private Tuple<string, Book, List<AuthorMetadata>> GetGoodreadsBookInfoDirect(string foreignBookId, string editionId)
        {
            if (editionId.IsNotNullOrWhiteSpace())
            {
                Book book = null;

                try
                {
                    book = _goodreadsProxy.GetBookInfo(editionId);
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Goodreads could not supply edition {0} of work {1}", editionId, foreignBookId);
                }

                if (book != null && book.ForeignBookId == foreignBookId && book.AuthorMetadata?.Value != null)
                {
                    var bookAuthorMetadata = book.AuthorMetadata.Value;
                    return Tuple.Create(bookAuthorMetadata.ForeignAuthorId, book, new List<AuthorMetadata> { bookAuthorMetadata });
                }

                if (book != null && book.ForeignBookId != foreignBookId)
                {
                    _logger.Warn("Goodreads says edition {0} belongs to work {1}, not {2}; not using it", editionId, book.ForeignBookId, foreignBookId);
                }
            }

            throw new BookInfoException("Metadata proxy is unavailable and Goodreads could not confirm an edition of work {0}", foreignBookId);
        }

        private Tuple<string, Book, List<AuthorMetadata>> GetBookInfoFromProvider(string providerKey, string rawId, string compositeForeignId)
        {
            var result = CallProvider(providerKey, compositeForeignId, () => _metadataProviderService.GetBookInfo(providerKey, rawId));

            if (result == null)
            {
                throw new BookNotFoundException(compositeForeignId);
            }

            var authorName = result.Authors?.FirstOrDefault() ?? "Unknown Author";

            // If this author is already in the library (added via a different provider/source
            // originally), reuse their real id instead of a fresh provider-specific one - otherwise
            // this would try to create a colliding duplicate author record for the same person.
            var authorMetadata = BookInfoMapper.MapProviderAuthorMetadata(
                providerKey,
                _authorService.FindByName(authorName)?.Metadata.Value.ForeignAuthorId ?? ProviderForeignId.ForAuthor(providerKey, result.AuthorForeignId, authorName),
                authorName);

            var edition = result.Editions?.FirstOrDefault() ?? new MetadataEditionResult();
            var book = BookInfoMapper.MapProviderBook(providerKey, compositeForeignId, result, edition);

            book.Author = NewProviderAuthor(authorMetadata);
            book.AuthorMetadata = authorMetadata;

            return Tuple.Create(authorMetadata.ForeignAuthorId, book, new List<AuthorMetadata> { authorMetadata });
        }

        // An author from a provider only ever has the books that were added one by one: no book list is returned,
        // so a refresh neither fills the library with everything they wrote nor compares it with a partial list.
        // Each of those books is refreshed by its own id.
        //
        // Not being able to look the author up is no reason to treat them as gone either - a refresh deletes an
        // author without files it is told is gone - so one that is in the library keeps what is known about them.
        private Author GetAuthorInfoFromProvider(string providerKey, string rawId, string compositeForeignId)
        {
            MetadataAuthorResult result = null;

            try
            {
                result = _metadataProviderService.GetAuthorInfo(providerKey, rawId);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not look up author {0}", compositeForeignId);
            }

            AuthorMetadata metadata;

            if (result != null && result.Name.IsNotNullOrWhiteSpace())
            {
                metadata = BookInfoMapper.MapProviderAuthorMetadata(providerKey, compositeForeignId, result.Name);
                metadata.Overview = result.Description;

                if (result.ImageUrl.IsNotNullOrWhiteSpace())
                {
                    metadata.Images.Add(new MediaCover.MediaCover { Url = result.ImageUrl, RemoteUrl = result.ImageUrl, CoverType = MediaCover.MediaCoverTypes.Poster });
                }
            }
            else
            {
                metadata = _authorService.FindById(compositeForeignId)?.Metadata.Value ?? throw new AuthorNotFoundException(compositeForeignId);
            }

            return NewProviderAuthor(metadata);
        }

        private static Author NewProviderAuthor(AuthorMetadata metadata)
        {
            return new Author
            {
                CleanName = Parser.Parser.CleanAuthorName(metadata.Name),
                Metadata = metadata,
                Books = new List<Book>(),
                Series = new List<Series>(),
                Monitored = false
            };
        }

        // A provider that can't be asked hasn't said the book is gone, so never let that look like "not found".
        private static T CallProvider<T>(string providerKey, string foreignId, Func<T> call)
        {
            try
            {
                return call();
            }
            catch (Exception ex) when (ex is not BookInfoException)
            {
                throw new BookInfoException("{0} could not be reached to look up {1}", ex, providerKey, foreignId);
            }
        }

        // "goodreads-proxy" is an opt-in, per-author variant of the "goodreads" pin. It keeps the same
        // Goodreads id space (so nothing about identity changes) but fetches the author's book list
        // from the local metadata proxy first instead of straight from Goodreads. The direct
        // author/list feed carries no language for any edition, which makes a language-restricted
        // metadata profile either drop every new book (only "eng" allowed) or let every foreign
        // edition in ("eng, null"). The proxy's list is deduplicated and has real languages.
        // The trade-off is freshness: the proxy may serve an author for days, where the direct feed
        // is at most a day old.
        private static bool IsGoodreadsProxySource(string metadataSource)
        {
            return metadataSource.IsNotNullOrWhiteSpace() &&
                   metadataSource.Equals(GoodreadsProxySource, StringComparison.OrdinalIgnoreCase);
        }

        private Author GetGoodreadsProxyAuthorInfo(string foreignAuthorId, bool allowPartial)
        {
            Author author;

            try
            {
                author = PollAuthor(foreignAuthorId);
            }
            catch (Exception ex) when (!allowPartial)
            {
                // Goodreads' own feed has no genres or languages, few series and one edition per book. For an author
                // who is already in the library that takes away more than it adds.
                throw new BookInfoException("The metadata proxy could not supply author {0}", ex, foreignAuthorId);
            }
            catch (Exception ex)
            {
                // Any miss falls back, including a clean "not found". Unlike the book path (where a
                // work id and an edition id are different numbering spaces, so a retry can return a
                // wrong book), an author id is the same in the proxy and on Goodreads, and a refresh
                // treats "not found" as the author being gone - an author with no files is deleted.
                // So only Goodreads' own answer to the same id is allowed to say that.
                _logger.Warn(ex, "Local metadata proxy could not supply author {0}, falling back to Goodreads directly", foreignAuthorId);
                author = GetAuthorInfoFromSource("goodreads", foreignAuthorId, true);
            }

            // Whichever path resolved it, keep the pin so later refreshes route back here.
            author.Metadata.Value.MetadataSource = GoodreadsProxySource;
            return author;
        }

        private Author GetAuthorInfoFromSource(string metadataSource, string foreignAuthorId, bool allowPartial)
        {
            if (IsGoodreadsProxySource(metadataSource))
            {
                return GetGoodreadsProxyAuthorInfo(foreignAuthorId, allowPartial);
            }

            if (metadataSource.Equals("goodreads", StringComparison.OrdinalIgnoreCase))
            {
                if (!long.TryParse(foreignAuthorId, out var goodreadsAuthorId))
                {
                    throw new AuthorNotFoundException(foreignAuthorId);
                }

                return _goodreadsProxy.GetAuthorInfo(goodreadsAuthorId);
            }

            var result = _metadataProviderService.GetAuthorInfo(metadataSource, foreignAuthorId);

            if (result == null)
            {
                throw new AuthorNotFoundException(foreignAuthorId);
            }

            return BookInfoMapper.MapProviderAuthorResult(metadataSource, result);
        }

        private Author MapMetadataResultToAuthor(MetadataSearchResult result)
        {
            var name = result.Title ?? "Unknown";
            var metadata = BookInfoMapper.MapProviderAuthorMetadata(result.ProviderKey, ProviderForeignId.ForAuthor(result.ProviderKey, result.ForeignId, name), name);

            metadata.Overview = result.Description ?? string.Empty;

            if (result.Url.IsNotNullOrWhiteSpace())
            {
                metadata.Links.Add(new Links { Url = result.Url, Name = BookInfoMapper.ProviderLinkName(result.ProviderKey) });
            }

            if (result.CoverUrl.IsNotNullOrWhiteSpace())
            {
                metadata.Images.Add(new MediaCover.MediaCover
                {
                    CoverType = MediaCover.MediaCoverTypes.Poster,
                    Url = result.CoverUrl,
                    RemoteUrl = result.CoverUrl
                });
            }

            return NewProviderAuthor(metadata);
        }

        private Book MapMetadataResultToBook(MetadataSearchResult result)
        {
            var authorName = result.Authors?.FirstOrDefault() ?? "Unknown Author";
            var book = BookInfoMapper.MapProviderSearchResult(result);

            // Point at the library's own author and book when they are already there, under whatever id, so the
            // search shows the book as owned instead of offering it a second time.
            var author = _authorService.FindByName(authorName);

            if (author == null)
            {
                author = NewProviderAuthor(BookInfoMapper.MapProviderAuthorMetadata(
                    result.ProviderKey,
                    ProviderForeignId.ForAuthor(result.ProviderKey, result.AuthorForeignId, authorName),
                    authorName));
            }
            else
            {
                var dbBook = _bookService.FindById(book.ForeignBookId) ?? _bookService.FindByTitle(author.AuthorMetadataId, book.Title);

                if (dbBook != null)
                {
                    book.UseDbFieldsFrom(dbBook);
                    book.ForeignBookId = dbBook.ForeignBookId;
                    book.TitleSlug = dbBook.TitleSlug;
                }
            }

            book.Author = author;
            book.AuthorMetadata = author.Metadata.Value;
            book.AuthorMetadataId = author.AuthorMetadataId;

            return book;
        }
    }
}
