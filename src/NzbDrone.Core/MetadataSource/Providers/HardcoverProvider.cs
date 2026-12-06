using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MetadataSource.BookInfo;

namespace NzbDrone.Core.MetadataSource.Providers
{
    /// <summary>
    /// Hardcover.app GraphQL API provider.
    /// Endpoint: https://api.hardcover.app/v1/graphql
    /// Requires a free API token (Bearer auth).
    /// Rate limit: 60 req/min, 30s timeout, max query depth 3.
    /// </summary>
    public class HardcoverProvider : IMetadataProvider
    {
        private const string GraphQlEndpoint = "https://api.hardcover.app/v1/graphql";
        private const string BookUrl = "https://hardcover.app/books/";
        private const string AuthorUrl = "https://hardcover.app/authors/";
        private const int TimeoutSeconds = 15;

        private const string SearchBooksQuery = @"
            query SearchBooks($query: String!) {
                search(query: $query, query_type: ""Book"", per_page: 20) { results }
            }";

        private const string SearchAuthorsQuery = @"
            query SearchAuthors($query: String!) {
                search(query: $query, query_type: ""Author"", per_page: 10) { results }
            }";

        // reading_format_id 2 is "Listened": the audiobook editions, best known first. Plenty of books that exist as
        // an audiobook aren't listed as one yet, so also ask for the best known English edition of any kind.
        private const string BookQuery = @"
            query GetBook($where: books_bool_exp!) {
                books(where: $where, limit: 1) {
                    id slug title description release_date rating ratings_count pages
                    image { url }
                    contributions { contribution author { id name } }
                    book_series { position details featured series { name } }
                    editions(where: {reading_format_id: {_eq: 2}}, order_by: [{users_count: desc}, {id: asc}], limit: 20) {
                        asin isbn_13 release_date
                        language { code3 }
                        publisher { name }
                        image { url }
                    }
                    print_editions: editions(where: {language: {code3: {_eq: ""eng""}}}, order_by: [{users_count: desc}, {id: asc}], limit: 1) {
                        isbn_13 release_date
                        language { code3 }
                        publisher { name }
                        image { url }
                    }
                }
            }";

        private const string AuthorQuery = @"
            query GetAuthor($where: authors_bool_exp!) {
                authors(where: $where, limit: 1) { id name bio image { url } }
            }";

        private readonly IHttpClient _httpClient;
        private readonly IConfigService _configService;
        private readonly Logger _logger;

        public string Key => "hardcover";
        public string DisplayName => "Hardcover";
        public bool RequiresAuth => true;

        public HardcoverProvider(IHttpClient httpClient,
            NzbDrone.Core.Configuration.IConfigService configService,
            Logger logger)
        {
            _httpClient = httpClient;
            _configService = configService;
            _logger = logger;
        }

        private string GetApiToken()
        {
            var configs = _configService.GetMetadataProviderConfigs();
            var config = configs.FirstOrDefault(c =>
                c.Key.Equals(Key, StringComparison.OrdinalIgnoreCase));

            if (config?.Settings != null &&
                config.Settings.TryGetValue("apiToken", out var token) &&
                !string.IsNullOrWhiteSpace(token))
            {
                return token;
            }

            return null;
        }

        public List<MetadataSearchResult> SearchBooks(string query)
        {
            return ExecuteSearch(SearchBooksQuery, query).Select(ParseBookSearchHit).Where(r => r != null).ToList();
        }

        public List<MetadataSearchResult> SearchAuthors(string query)
        {
            return ExecuteSearch(SearchAuthorsQuery, query).Select(ParseAuthorSearchHit).Where(r => r != null).ToList();
        }

        public MetadataSearchResult SearchByIsbn(string isbn)
        {
            var results = SearchBooks(isbn);
            return results.FirstOrDefault(r =>
                r.Isbn == isbn || r.Isbn13 == isbn ||
                (r.ExternalIds != null && r.ExternalIds.Values.Contains(isbn)));
        }

        public MetadataSearchResult SearchByAsin(string asin)
        {
            var results = SearchBooks(asin);
            return results.FirstOrDefault();
        }

        // Throws when Hardcover can't be asked; null only means Hardcover answered that it has no such author.
        public MetadataAuthorResult GetAuthorInfo(string foreignId)
        {
            var author = (ExecuteQuery(AuthorQuery, new JObject { ["where"] = WhereId(foreignId) })["authors"] as JArray)?.FirstOrDefault();

            if (author == null)
            {
                return null;
            }

            return new MetadataAuthorResult
            {
                ForeignId = author.Value<string>("id"),
                ProviderKey = Key,
                Name = author.Value<string>("name"),
                Description = author.Value<string>("bio"),
                ImageUrl = ImageUrl(author)
            };
        }

        // Throws when Hardcover can't be asked; null only means Hardcover answered that it has no such book.
        public MetadataBookResult GetBookInfo(string foreignId)
        {
            var book = (ExecuteQuery(BookQuery, new JObject { ["where"] = WhereId(foreignId) })["books"] as JArray)?.FirstOrDefault();

            if (book == null)
            {
                return null;
            }

            var id = book.Value<string>("id");
            var authors = AuthorsOf(book["contributions"]);

            var editions = (book["editions"] as JArray ?? new JArray()).ToList();
            var edition = editions.FirstOrDefault(e => LanguageOf(e) == "eng" && e.Value<string>("asin").IsNotNullOrWhiteSpace()) ??
                          editions.FirstOrDefault(e => LanguageOf(e) == "eng") ??
                          editions.FirstOrDefault(e => LanguageOf(e) == null);

            var isAudiobook = edition != null;
            edition ??= (book["print_editions"] as JArray)?.FirstOrDefault() ?? editions.FirstOrDefault();

            var releaseDate = ParseDate(book.Value<string>("release_date"));
            var coverUrl = ImageUrl(book) ?? (edition == null ? null : ImageUrl(edition));

            return new MetadataBookResult
            {
                ForeignId = id,
                ProviderKey = Key,
                Title = book.Value<string>("title"),
                Authors = authors.Select(a => a.Value<string>("name")).ToList(),
                AuthorForeignId = authors.FirstOrDefault()?.Value<string>("id"),
                Description = book.Value<string>("description"),
                CoverUrl = coverUrl,
                ReleaseDate = releaseDate,
                Url = PageUrl(BookUrl, book.Value<string>("slug")),
                Series = SeriesOf(book["book_series"] as JArray),
                Editions = new List<MetadataEditionResult>
                {
                    new MetadataEditionResult
                    {
                        ForeignId = id,
                        Title = book.Value<string>("title"),
                        Asin = edition?.Value<string>("asin"),
                        Isbn13 = edition?.Value<string>("isbn_13"),
                        Format = isAudiobook ? "Audiobook" : null,
                        Language = edition == null ? null : LanguageOf(edition),
                        Publisher = (edition?["publisher"] as JObject)?.Value<string>("name"),
                        PageCount = book.Value<int?>("pages"),
                        CoverUrl = coverUrl,
                        ReleaseDate = ParseDate(edition?.Value<string>("release_date")) ?? releaseDate,
                        RatingCount = book.Value<int?>("ratings_count") ?? 0,
                        AverageRating = book.Value<double?>("rating") ?? 0
                    }
                }
            };
        }

        public bool TestConnection()
        {
            try
            {
                var token = GetApiToken();
                if (string.IsNullOrWhiteSpace(token))
                {
                    _logger.Warn("Hardcover API token not configured");
                    return false;
                }

                var results = SearchBooks("test");
                return results.Any();
            }
            catch
            {
                return false;
            }
        }

        private JObject ExecuteQuery(string query, JObject variables)
        {
            var token = GetApiToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new BookInfoException("The Hardcover API token is not configured");
            }

            var request = new HttpRequest(GraphQlEndpoint)
            {
                AllowAutoRedirect = true,
                SuppressHttpError = true,
                RequestTimeout = TimeSpan.FromSeconds(TimeoutSeconds)
            };
            request.Headers.Accept = "application/json";
            request.Headers.ContentType = "application/json";

            // Token may or may not include "Bearer " prefix
            request.Headers.Add("Authorization", token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? token : $"Bearer {token}");

            request.Method = HttpMethod.Post;
            request.ContentData = Encoding.UTF8.GetBytes(new JObject { ["query"] = query, ["variables"] = variables }.ToString());

            var response = _httpClient.Execute(request);

            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new BookInfoException("Hardcover answered with {0}", response.StatusCode);
            }

            var json = JObject.Parse(response.Content);

            if (json["errors"] is JArray errors && errors.Any())
            {
                throw new BookInfoException("Hardcover reported an error: {0}", errors.First()["message"]);
            }

            return json["data"] as JObject ?? throw new BookInfoException("Hardcover sent an empty answer");
        }

        private List<JToken> ExecuteSearch(string query, string searchTerm)
        {
            if (GetApiToken() == null)
            {
                _logger.Debug("Hardcover API token not configured, skipping");
                return new List<JToken>();
            }

            try
            {
                var results = ExecuteQuery(query, new JObject { ["query"] = searchTerm })["search"]?["results"];

                // Hardcover's API has returned "results" as either a JSON-encoded
                // string that needs re-parsing, or as an object directly - handle both.
                if (results?.Type == JTokenType.String && results.Value<string>().IsNotNullOrWhiteSpace())
                {
                    results = JObject.Parse(results.Value<string>());
                }

                return ((results as JObject)?["hits"] as JArray)?.ToList() ?? new List<JToken>();
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Hardcover search failed");
                return new List<JToken>();
            }
        }

        // Anything Hardcover doesn't know comes back as an explicit null, so every value is read as nullable.
        private MetadataSearchResult ParseBookSearchHit(JToken hit)
        {
            try
            {
                var document = hit["document"] ?? hit;

                var id = document.Value<string>("id");
                var slug = document.Value<string>("slug");
                var title = document.Value<string>("title");

                if (id.IsNullOrWhiteSpace() || title.IsNullOrWhiteSpace())
                {
                    return null;
                }

                var authors = AuthorsOf(document["contributions"]);
                var authorNames = authors.Any() ? authors.Select(a => a.Value<string>("name")).ToList() : Strings(document["author_names"]);
                var isbns = Strings(document["isbns"]);

                var externalIds = new Dictionary<string, string> { { "hardcover", id } };

                if (slug != null)
                {
                    externalIds["hardcover_slug"] = slug;
                }

                var releaseYear = document.Value<int?>("release_year");

                return new MetadataSearchResult
                {
                    // The id, not the slug: a slug changes when somebody corrects the title.
                    ForeignId = id,
                    ProviderKey = Key,
                    Title = title,
                    Subtitle = document.Value<string>("subtitle"),
                    Authors = authorNames,
                    AuthorForeignId = authors.FirstOrDefault()?.Value<string>("id"),
                    Isbn = isbns.FirstOrDefault(x => x.Length == 10),
                    Isbn13 = isbns.FirstOrDefault(x => x.Length == 13),
                    Description = document.Value<string>("description"),
                    CoverUrl = ImageUrl(document),
                    Url = PageUrl(BookUrl, slug),
                    PageCount = document.Value<int?>("pages"),
                    PublishedYear = releaseYear,
                    ReleaseDate = ParseDate(document.Value<string>("release_date")),
                    Genres = Strings(document["genres"]).Take(5).ToList(),
                    Series = document["featured_series"] is JObject series ? SeriesOf(new JArray(series)) : null,
                    ExternalIds = externalIds
                };
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Failed to parse Hardcover book search hit");
                return null;
            }
        }

        private MetadataSearchResult ParseAuthorSearchHit(JToken hit)
        {
            try
            {
                var document = hit["document"] ?? hit;

                var id = document.Value<string>("id");
                var name = document.Value<string>("name");
                var slug = document.Value<string>("slug");

                if (id.IsNullOrWhiteSpace() || name.IsNullOrWhiteSpace())
                {
                    return null;
                }

                var externalIds = new Dictionary<string, string> { { "hardcover_author", id } };

                if (slug != null)
                {
                    externalIds["hardcover_author_slug"] = slug;
                }

                return new MetadataSearchResult
                {
                    ForeignId = id,
                    ProviderKey = Key,
                    Title = name,
                    Authors = new List<string> { name },
                    CoverUrl = ImageUrl(document),
                    Url = PageUrl(AuthorUrl, slug),
                    ExternalIds = externalIds
                };
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Failed to parse Hardcover author search hit");
                return null;
            }
        }

        private static JObject WhereId(string foreignId)
        {
            return int.TryParse(foreignId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                ? new JObject { ["id"] = new JObject { ["_eq"] = id } }
                : new JObject { ["slug"] = new JObject { ["_eq"] = foreignId } };
        }

        // The writers only: Hardcover lists narrators, translators and illustrators as contributors too.
        private static List<JToken> AuthorsOf(JToken contributions)
        {
            var named = (contributions as JArray ?? new JArray())
                .Where(c => (c["author"] as JObject)?.Value<string>("name").IsNotNullOrWhiteSpace() ?? false)
                .ToList();

            var writers = named.Where(c => c.Value<string>("contribution") is var role && (role.IsNullOrWhiteSpace() || role == "Author")).ToList();

            return (writers.Any() ? writers : named).Select(c => c["author"]).ToList();
        }

        private static MetadataSeriesLink SeriesOf(JArray series)
        {
            var link = series?
                .Where(s => (s["series"] as JObject)?.Value<string>("name").IsNotNullOrWhiteSpace() ?? false)
                .OrderByDescending(s => s.Value<bool?>("featured") ?? false)
                .FirstOrDefault();

            if (link == null)
            {
                return null;
            }

            return new MetadataSeriesLink
            {
                SeriesTitle = link["series"].Value<string>("name"),
                Position = link.Value<double?>("position")?.ToString(CultureInfo.InvariantCulture) ?? link.Value<string>("details")
            };
        }

        private static string LanguageOf(JToken edition)
        {
            return (edition["language"] as JObject)?.Value<string>("code3").CanonicalizeLanguage();
        }

        private static string PageUrl(string baseUrl, string slug)
        {
            return slug.IsNullOrWhiteSpace() ? null : baseUrl + slug;
        }

        private static string ImageUrl(JToken token)
        {
            return (token["image"] as JObject)?.Value<string>("url");
        }

        private static List<string> Strings(JToken token)
        {
            return (token as JArray ?? new JArray()).Select(x => x.Value<string>()).Where(x => x.IsNotNullOrWhiteSpace()).ToList();
        }

        private static DateTime? ParseDate(string date)
        {
            return DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed) ? parsed : null;
        }
    }
}
