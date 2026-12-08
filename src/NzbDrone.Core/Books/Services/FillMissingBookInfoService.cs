using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource.Providers;

namespace NzbDrone.Core.Books
{
    public interface IFillMissingBookInfo
    {
        void Fill(int bookId);
        void FillAuthor(int authorId);
    }

    // Goodreads' own API, which is asked when the metadata proxy can't answer, has no genres and no languages. Look the
    // book up on Audible and Hardcover and add what is missing. Nothing that is already known is changed, and only a
    // book with the same title and author counts. What belongs to one edition (ASIN, ISBN, publisher, page count) is left
    // alone, because theirs is another edition.
    public class FillMissingBookInfoService : IFillMissingBookInfo
    {
        // Audible first: its genres are a fixed list, Hardcover's are whatever its users typed.
        private static readonly string[] ProviderKeys = { "audible", "hardcover" };
        private static readonly string[] EnglishIsbnPrefixes = { "9780", "9781", "9798" };
        private static readonly char[] NotInGenres = { ';', ':', '(', ')' };

        private readonly IBookService _bookService;
        private readonly IEditionService _editionService;
        private readonly IMetadataProviderService _metadataProviderService;
        private readonly IEventAggregator _eventAggregator;
        private readonly Logger _logger;

        public FillMissingBookInfoService(IBookService bookService,
                                          IEditionService editionService,
                                          IMetadataProviderService metadataProviderService,
                                          IEventAggregator eventAggregator,
                                          Logger logger)
        {
            _bookService = bookService;
            _editionService = editionService;
            _metadataProviderService = metadataProviderService;
            _eventAggregator = eventAggregator;
            _logger = logger;
        }

        public void FillAuthor(int authorId)
        {
            foreach (var book in _bookService.GetBooksByAuthor(authorId))
            {
                Fill(book.Id);
            }
        }

        // An extra, so it never makes an add or a refresh fail.
        public void Fill(int bookId)
        {
            try
            {
                FillBook(bookId);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Could not look up the missing info of book {0}", bookId);
            }
        }

        private void FillBook(int bookId)
        {
            var book = _bookService.GetBook(bookId);
            var edition = GetEdition(bookId);

            if (edition == null || (HasGenres(book) && edition.Language.IsNotNullOrWhiteSpace() && edition.Overview.IsNotNullOrWhiteSpace()))
            {
                return;
            }

            _logger.ProgressInfo("Looking up missing info for {0}", book.Title);

            var authorName = book.Author.Value.Name;
            var genres = new List<string>();
            string language = null;
            string overview = null;

            foreach (var key in EnabledProviders())
            {
                var matches = _metadataProviderService.SearchBooks(key, $"{book.Title} {authorName}")
                    .Where(x => IsSameBook(x, book.Title, authorName))
                    .OrderByDescending(x => x.Genres.Any())
                    .ToList();

                // A translation can have the same title. Its genres would do, its description wouldn't.
                var match = matches.FirstOrDefault(x => x.Language == "eng") ?? matches.FirstOrDefault(x => x.Language.IsNullOrWhiteSpace());

                if (match == null)
                {
                    continue;
                }

                // Audible's search doesn't include genres, its details do.
                if (match.Genres.Empty() && match.Asin.IsNotNullOrWhiteSpace() && !HasGenres(book) && genres.Empty())
                {
                    match.Genres = _metadataProviderService.SearchBooks(key, match.Asin).FirstOrDefault(x => x.Asin == match.Asin)?.Genres ?? new List<string>();
                }

                genres = genres.Any() ? genres : match.Genres.Where(x => x.IsNotNullOrWhiteSpace() && x.IndexOfAny(NotInGenres) < 0).Select(x => x.Trim()).ToList();
                overview ??= match.Description.IsNullOrWhiteSpace() ? null : match.Description;
                language ??= IsEnglish(edition, matches) ? "eng" : null;

                if ((HasGenres(book) || genres.Any()) &&
                    (edition.Language.IsNotNullOrWhiteSpace() || language != null) &&
                    (edition.Overview.IsNotNullOrWhiteSpace() || overview != null))
                {
                    break;
                }
            }

            Save(bookId, edition.Id, genres, language, overview);
        }

        // The lookups take a while, so fill in the records as they are now rather than as they were before.
        private void Save(int bookId, int editionId, List<string> genres, string language, string overview)
        {
            var book = _bookService.GetBook(bookId);
            var edition = GetEdition(bookId);

            if (edition == null || edition.Id != editionId)
            {
                return;
            }

            var fillGenres = !HasGenres(book) && genres.Any();
            var fillLanguage = edition.Language.IsNullOrWhiteSpace() && language != null;
            var fillOverview = edition.Overview.IsNullOrWhiteSpace() && overview != null;

            if (fillGenres)
            {
                book.Genres = genres;
                _bookService.UpdateMany(new List<Book> { book });
            }

            if (fillLanguage || fillOverview)
            {
                edition.Language = fillLanguage ? language : edition.Language;
                edition.Overview = fillOverview ? overview : edition.Overview;
                _editionService.UpdateMany(new List<Edition> { edition });
            }

            if (fillGenres || fillLanguage || fillOverview)
            {
                _logger.Info("Filled in missing info for {0}: genres {1}, language {2}, description {3}", book, fillGenres, fillLanguage, fillOverview);
                _eventAggregator.PublishEvent(new BookUpdatedEvent(_bookService.GetBook(bookId)));
            }
        }

        private Edition GetEdition(int bookId)
        {
            return _editionService.GetEditionsByBook(bookId).GetMonitoredEdition();
        }

        private IEnumerable<string> EnabledProviders()
        {
            var enabled = _metadataProviderService.GetProviderConfigs().Where(x => x.Enabled).Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

            return ProviderKeys.Where(enabled.Contains);
        }

        private static bool HasGenres(Book book)
        {
            return book.Genres?.Any() ?? false;
        }

        private static bool IsSameBook(MetadataSearchResult result, string title, string authorName)
        {
            var wanted = FuzzyMatcher.Normalize(title);

            return wanted.IsNotNullOrWhiteSpace() &&
                   (FuzzyMatcher.Normalize(result.Title) == wanted || FuzzyMatcher.Normalize($"{result.Title} {result.Subtitle}") == wanted) &&
                   result.Authors.Any(x => NameKey(x) == NameKey(authorName));
        }

        // "H.P. Lovecraft" is "H. P. Lovecraft".
        private static string NameKey(string name)
        {
            return FuzzyMatcher.Normalize(name).Replace(" ", "");
        }

        // A translation often keeps the title, so the book existing in English doesn't make this edition English. Its ISBN
        // says which language area it is from; without one, there must be no version in another language to confuse it with.
        private static bool IsEnglish(Edition edition, List<MetadataSearchResult> matches)
        {
            if (matches.All(x => x.Language != "eng"))
            {
                return false;
            }

            return edition.Isbn13.IsNotNullOrWhiteSpace()
                ? EnglishIsbnPrefixes.Any(edition.Isbn13.StartsWith)
                : matches.All(x => x.Language == "eng");
        }
    }
}
