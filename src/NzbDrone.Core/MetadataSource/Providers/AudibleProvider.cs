using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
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
    /// Metadata provider for the Audible catalog. Searches use the catalog API; a single
    /// book is read from the Audnexus community API, which knows more about it (genres, full
    /// size cover), with the catalog as the backup.
    /// No authentication required for either endpoint.
    /// </summary>
    public class AudibleProvider : IMetadataProvider
    {
        private const string AudnexusBaseUrl = "https://api.audnex.us";
        private const string ResponseGroups = "product_attrs,product_desc,product_extended_attrs,contributors,series,media";
        private const int MaxResults = 10;
        private const int TimeoutSeconds = 10;

        private static readonly Dictionary<string, string> RegionMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "us", ".com" },
            { "ca", ".ca" },
            { "uk", ".co.uk" },
            { "au", ".com.au" },
            { "fr", ".fr" },
            { "de", ".de" },
            { "jp", ".co.jp" },
            { "it", ".it" },
            { "in", ".in" },
            { "es", ".es" }
        };

        private static readonly Regex AsinPattern = new Regex(@"^[A-Z0-9]{10}$", RegexOptions.Compiled);

        private readonly IHttpClient _httpClient;
        private readonly IConfigService _configService;
        private readonly Logger _logger;

        public string Key => "audible";
        public string DisplayName => "Audible";
        public bool RequiresAuth => false;

        public AudibleProvider(IHttpClient httpClient, IConfigService configService, Logger logger)
        {
            _httpClient = httpClient;
            _configService = configService;
            _logger = logger;
        }

        public List<MetadataSearchResult> SearchBooks(string query)
        {
            return Search("keywords", query);
        }

        public List<MetadataSearchResult> SearchAuthors(string query)
        {
            // There is no author search, so collect the authors of the books found for that name.
            return Search("author", query)
                .Where(b => b.Authors.Any())
                .Select(b => new MetadataSearchResult
                {
                    ForeignId = b.AuthorForeignId ?? b.Authors.First().ToLowerInvariant().Replace(" ", "-"),
                    ProviderKey = Key,
                    Title = b.Authors.First(),
                    Authors = new List<string> { b.Authors.First() }
                })
                .DistinctBy(a => a.ForeignId)
                .ToList();
        }

        public MetadataSearchResult SearchByIsbn(string isbn)
        {
            // Audible doesn't index by ISBN well; try a general search
            return SearchBooks(isbn).FirstOrDefault();
        }

        public MetadataSearchResult SearchByAsin(string asin)
        {
            return string.IsNullOrWhiteSpace(asin) ? null : Lookup(asin.Trim().ToUpperInvariant());
        }

        // Throws when Audnexus can't be asked; null only means there is nothing to look up.
        public MetadataAuthorResult GetAuthorInfo(string foreignId)
        {
            // An id made from the author's name (Audible has no id for some authors) can't be looked up.
            if (!IsValidAsin(foreignId))
            {
                return null;
            }

            var author = GetJson($"{AudnexusBaseUrl}/authors/{foreignId}?region={GetRegion()}");

            if (author == null || author.Value<string>("name").IsNullOrWhiteSpace())
            {
                return null;
            }

            return new MetadataAuthorResult
            {
                ForeignId = foreignId,
                ProviderKey = Key,
                Name = author.Value<string>("name"),
                Description = author.Value<string>("description"),
                ImageUrl = author.Value<string>("image")
            };
        }

        // Throws when neither service can be asked; null only means Audible has no such audiobook.
        public MetadataBookResult GetBookInfo(string foreignId)
        {
            var book = Lookup(foreignId);

            if (book == null)
            {
                return null;
            }

            return new MetadataBookResult
            {
                ForeignId = book.ForeignId,
                ProviderKey = Key,
                Title = book.Title,
                Authors = book.Authors,
                AuthorForeignId = book.AuthorForeignId,
                Description = book.Description,
                CoverUrl = book.CoverUrl,
                ReleaseDate = book.ReleaseDate,
                Url = book.Url,
                Series = book.Series,
                ExternalIds = book.ExternalIds,
                Editions = new List<MetadataEditionResult>
                {
                    new MetadataEditionResult
                    {
                        ForeignId = book.ForeignId,
                        Title = book.Title,
                        Asin = book.Asin,
                        Isbn = book.Isbn,
                        Isbn13 = book.Isbn13,
                        Format = "Audiobook",
                        Publisher = book.Publisher,
                        Language = book.Language,
                        CoverUrl = book.CoverUrl,
                        PublishedYear = book.PublishedYear,
                        ReleaseDate = book.ReleaseDate
                    }
                }
            };
        }

        public bool TestConnection()
        {
            try
            {
                var region = GetRegion();
                var tld = GetTld(region);
                var url = $"https://api.audible{tld}/1.0/catalog/products?num_results=1&title=test";

                var request = new HttpRequest(url)
                {
                    AllowAutoRedirect = true,
                    RequestTimeout = TimeSpan.FromSeconds(5)
                };

                var response = _httpClient.Get(request);
                return response.StatusCode == HttpStatusCode.OK;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Audible test connection failed");
                return false;
            }
        }

        private List<MetadataSearchResult> Search(string field, string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return new List<MetadataSearchResult>();
            }

            try
            {
                var asin = query.Trim().ToUpperInvariant();

                // A ten letter title looks like an ASIN too, so go on to search when there is no such product.
                if (IsValidAsin(asin) && asin.Any(char.IsDigit))
                {
                    var item = Lookup(asin);

                    if (item != null)
                    {
                        return new List<MetadataSearchResult> { item };
                    }
                }

                var url = $"{CatalogUrl()}?num_results={MaxResults}&products_sort_by=Relevance&response_groups={ResponseGroups}&{field}={Uri.EscapeDataString(query)}";
                var products = GetJson(url)?["products"] as JArray ?? new JArray();

                // Podcasts and shows are in the catalog too, but have no author.
                var results = products.OfType<JObject>()
                    .Select(CleanCatalogProduct)
                    .Where(r => r != null && r.Authors.Any())
                    .ToList();

                _logger.Debug("[Audible] {0} results", results.Count);

                return results;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "[Audible] Catalog search failed");
                return new List<MetadataSearchResult>();
            }
        }

        private MetadataSearchResult Lookup(string asin)
        {
            if (!IsValidAsin(asin))
            {
                return null;
            }

            try
            {
                var item = GetJson($"{AudnexusBaseUrl}/books/{asin}?region={GetRegion()}");

                if (item?.Value<string>("title").IsNotNullOrWhiteSpace() ?? false)
                {
                    return CleanResult(item);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "[Audible] Audnexus lookup failed for {0}, asking the Audible catalog", asin);
            }

            // The catalog answers an unknown ASIN with a product that has nothing but the ASIN.
            var product = GetJson($"{CatalogUrl()}/{asin}?response_groups={ResponseGroups}")?["product"] as JObject;

            return product == null ? null : CleanCatalogProduct(product);
        }

        private string PageUrl(string asin)
        {
            return $"https://www.audible{GetTld(GetRegion())}/pd/{asin}";
        }

        private string CatalogUrl()
        {
            return $"https://api.audible{GetTld(GetRegion())}/1.0/catalog/products";
        }

        // Null when the service says there is no such thing, an exception when it can't say.
        private JObject GetJson(string url)
        {
            _logger.Debug("[Audible] Requesting {0}", url);

            var response = _httpClient.Get(new HttpRequest(url)
            {
                AllowAutoRedirect = true,
                SuppressHttpError = true,
                RequestTimeout = TimeSpan.FromSeconds(TimeoutSeconds)
            });

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new BookInfoException("Audible lookup answered with {0}", response.StatusCode);
            }

            return JObject.Parse(response.Content);
        }

        private MetadataSearchResult CleanCatalogProduct(JObject product)
        {
            var asin = product.Value<string>("asin");
            var title = product.Value<string>("title");

            if (asin.IsNullOrWhiteSpace() || title.IsNullOrWhiteSpace())
            {
                return null;
            }

            var authors = NamedPeople(product["authors"]);
            var releaseDate = ParseDate(product.Value<string>("release_date"));

            // A book can be listed in several series (the trilogy and the universe it plays in); the first is the main one.
            var series = (product["series"] as JArray)?.FirstOrDefault();

            return new MetadataSearchResult
            {
                ForeignId = asin,
                ProviderKey = Key,
                Title = title,
                Subtitle = product.Value<string>("subtitle"),
                Authors = authors.Select(a => a.Value<string>("name")).ToList(),
                AuthorForeignId = authors.FirstOrDefault()?.Value<string>("asin"),
                Description = product.Value<string>("publisher_summary") ?? product.Value<string>("merchandising_summary"),
                CoverUrl = (product["product_images"] as JObject)?.Value<string>("500"),
                Url = PageUrl(asin),
                Asin = asin,
                Publisher = product.Value<string>("publisher_name"),
                Language = product.Value<string>("language").CanonicalizeLanguage(),
                ReleaseDate = releaseDate,
                PublishedYear = releaseDate?.Year,
                Series = SeriesLink(series?.Value<string>("title"), series?.Value<string>("sequence"))
            };
        }

        /// <summary>
        /// Map Audnexus response to our MetadataSearchResult, mirroring ABS cleanResult.
        /// </summary>
        private MetadataSearchResult CleanResult(JObject item)
        {
            var asin = item.Value<string>("asin") ?? string.Empty;
            var title = item.Value<string>("title") ?? string.Empty;
            var releaseDate = ParseDate(item);
            var isbn = item.Value<string>("isbn");

            var result = new MetadataSearchResult
            {
                ForeignId = asin,
                ProviderKey = Key,
                Title = title,
                Subtitle = item.Value<string>("subtitle"),
                Description = item.Value<string>("summary"),
                CoverUrl = item.Value<string>("image"),
                Url = PageUrl(asin),
                Asin = asin,
                Isbn = isbn?.Length == 10 ? isbn : null,
                Isbn13 = isbn?.Length == 13 ? isbn : null,
                Publisher = item.Value<string>("publisherName"),
                Language = item.Value<string>("language").CanonicalizeLanguage(),
                ReleaseDate = releaseDate,
                PublishedYear = releaseDate?.Year
            };

            var authors = NamedPeople(item["authors"]);
            result.Authors = authors.Select(a => a.Value<string>("name")).ToList();
            result.AuthorForeignId = authors.FirstOrDefault()?.Value<string>("asin");

            // Narrators as external ID
            var narrators = item["narrators"] as JArray;
            if (narrators != null)
            {
                var narratorNames = narrators
                    .Select(n => n.Value<string>("name"))
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .ToList();

                if (narratorNames.Any())
                {
                    result.ExternalIds["narrator"] = string.Join(", ", narratorNames);
                }
            }

            // Genres and tags
            var genres = item["genres"] as JArray;
            if (genres != null)
            {
                result.Genres = genres
                    .Where(g => g.Value<string>("type") == "genre")
                    .Select(g => g.Value<string>("name"))
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct()
                    .ToList();

                var tags = genres
                    .Where(g => g.Value<string>("type") == "tag")
                    .Select(g => g.Value<string>("name"))
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct()
                    .ToList();

                foreach (var tag in tags)
                {
                    if (!result.Genres.Contains(tag))
                    {
                        result.Genres.Add(tag);
                    }
                }
            }

            var seriesPrimary = item["seriesPrimary"] as JObject;
            result.Series = SeriesLink(seriesPrimary?.Value<string>("name"), seriesPrimary?.Value<string>("position"));

            // Duration
            var runtimeMin = item.Value<int?>("runtimeLengthMin");
            if (runtimeMin.HasValue && runtimeMin.Value > 0)
            {
                result.ExternalIds["durationMinutes"] = runtimeMin.Value.ToString();
            }

            // Format
            var formatType = item.Value<string>("formatType");
            if (!string.IsNullOrWhiteSpace(formatType))
            {
                result.ExternalIds["format"] = formatType;
            }

            return result;
        }

        /// <summary>
        /// Clean series sequence like ABS does — extract numeric portion.
        /// </summary>
        private static string CleanSeriesSequence(string sequence)
        {
            if (string.IsNullOrWhiteSpace(sequence))
            {
                return string.Empty;
            }

            var match = Regex.Match(sequence, @"\.\d+|\d+(?:\.\d+)?");
            return match.Success ? match.Value : sequence;
        }

        private string GetRegion()
        {
            var configs = _configService.GetMetadataProviderConfigs();
            var config = configs.FirstOrDefault(c =>
                c.Key.Equals(Key, StringComparison.OrdinalIgnoreCase));

            if (config?.Settings != null &&
                config.Settings.TryGetValue("region", out var region) &&
                !string.IsNullOrWhiteSpace(region))
            {
                return region.ToLowerInvariant();
            }

            return "us";
        }

        private static string GetTld(string region)
        {
            if (RegionMap.TryGetValue(region, out var tld))
            {
                return tld;
            }

            return ".com";
        }

        private static bool IsValidAsin(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && AsinPattern.IsMatch(value);
        }

        private static List<JToken> NamedPeople(JToken people)
        {
            return (people as JArray ?? new JArray()).Where(a => a.Value<string>("name").IsNotNullOrWhiteSpace()).ToList();
        }

        private static MetadataSeriesLink SeriesLink(string title, string position)
        {
            return title.IsNullOrWhiteSpace() ? null : new MetadataSeriesLink { SeriesTitle = title, Position = CleanSeriesSequence(position) };
        }

        // Audnexus sends a full timestamp, which the JSON reader has already turned into a date.
        private static DateTime? ParseDate(JObject item)
        {
            return item["releaseDate"]?.Type == JTokenType.Date ? item.Value<DateTime>("releaseDate").ToUniversalTime() : ParseDate(item.Value<string>("releaseDate"));
        }

        private static DateTime? ParseDate(string date)
        {
            return DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed) ? parsed : null;
        }
    }
}
