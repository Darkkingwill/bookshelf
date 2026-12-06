using System;
using System.Collections.Generic;
using System.Net;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource.BookInfo;
using NzbDrone.Core.MetadataSource.Providers;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MetadataSource.Providers
{
    [TestFixture]
    public class AudibleProviderFixture : CoreTest<AudibleProvider>
    {
        private const string Product = @"{""asin"": ""B0057YOIYI"", ""title"": ""Ex-Patriots"", ""authors"": [{""asin"": ""B001K8A7WG"", ""name"": ""Peter Clines""}],
            ""language"": ""english"", ""release_date"": ""2011-09-27"", ""publisher_name"": ""Audible Studios"", ""publisher_summary"": ""More zombies."",
            ""product_images"": {""500"": ""https://example.com/cover.jpg""}, ""series"": [{""title"": ""Ex-Heroes"", ""sequence"": ""2""}]}";

        private readonly List<string> _urls = new List<string>();

        [SetUp]
        public void Setup()
        {
            _urls.Clear();

            Mocker.GetMock<IConfigService>()
                .Setup(x => x.GetMetadataProviderConfigs())
                .Returns(new List<MetadataProviderConfig>());
        }

        private void GivenResponses(string audnexus, HttpStatusCode audnexusStatus, string catalog, HttpStatusCode catalogStatus = HttpStatusCode.OK)
        {
            Mocker.GetMock<IHttpClient>()
                .Setup(x => x.Get(It.IsAny<HttpRequest>()))
                .Callback((HttpRequest r) => _urls.Add(r.Url.FullUri))
                .Returns((HttpRequest r) => r.Url.FullUri.Contains("audnex")
                    ? new HttpResponse(r, new HttpHeader(), audnexus, audnexusStatus)
                    : new HttpResponse(r, new HttpHeader(), catalog, catalogStatus));
        }

        // Audible's "title" field finds nothing once the author's name is typed along with the title.
        [Test]
        public void should_search_by_keywords_so_title_and_author_can_be_combined()
        {
            GivenResponses("", HttpStatusCode.NotFound, "{\"products\":[" + Product + ", {\"asin\": \"B0PODCAST1\", \"title\": \"Some Podcast\", \"authors\": []}]}");

            var book = Subject.SearchBooks("ex-patriots peter clines").Should().ContainSingle().Subject;

            _urls.Should().ContainSingle().Which.Should().Contain("&keywords=ex-patriots%20peter%20clines");

            book.Title.Should().Be("Ex-Patriots");
            book.Authors.Should().Equal("Peter Clines");
            book.AuthorForeignId.Should().Be("B001K8A7WG");
            book.Url.Should().Be("https://www.audible.com/pd/B0057YOIYI");
            book.Language.Should().Be("eng");
            book.ReleaseDate.Should().Be(new DateTime(2011, 9, 27));
            book.Series.SeriesTitle.Should().Be("Ex-Heroes");
            book.Series.Position.Should().Be("2");
        }

        [Test]
        public void should_read_a_book_from_audnexus()
        {
            GivenResponses(@"{""asin"": ""B0057YOIYI"", ""title"": ""Ex-Patriots"", ""authors"": [{""asin"": ""B001K8A7WG"", ""name"": ""Peter Clines""}], ""language"": ""english"",
                ""releaseDate"": ""2011-09-27T00:00:00.000Z"", ""seriesPrimary"": {""name"": ""Ex-Heroes"", ""position"": ""2""}, ""isbn"": ""9780804136587""}",
                HttpStatusCode.OK,
                "");

            var book = Subject.GetBookInfo("B0057YOIYI");

            book.ReleaseDate.Should().Be(new DateTime(2011, 9, 27));
            book.Series.Position.Should().Be("2");
            book.Editions.Should().ContainSingle(e => e.Asin == "B0057YOIYI" && e.Isbn13 == "9780804136587" && e.Language == "eng" && e.Format == "Audiobook");
        }

        [TestCase(HttpStatusCode.NotFound)]
        [TestCase(HttpStatusCode.ServiceUnavailable)]
        public void should_read_a_book_from_the_catalog_when_audnexus_does_not_have_it(HttpStatusCode audnexusStatus)
        {
            GivenResponses("", audnexusStatus, "{\"product\":" + Product + "}");

            Subject.GetBookInfo("B0057YOIYI").Title.Should().Be("Ex-Patriots");
        }

        // That is how the catalog answers an ASIN it has never heard of.
        [Test]
        public void should_say_not_found_for_a_product_without_a_title()
        {
            GivenResponses("", HttpStatusCode.NotFound, "{\"product\":{\"asin\":\"B000000000\",\"asset_details\":[]}}");

            Subject.GetBookInfo("B000000000").Should().BeNull();
        }

        [Test]
        public void should_fail_when_neither_service_can_answer()
        {
            GivenResponses("", HttpStatusCode.ServiceUnavailable, "", HttpStatusCode.ServiceUnavailable);

            Action act = () => Subject.GetBookInfo("B0057YOIYI");

            act.Should().Throw<BookInfoException>();
        }
    }
}
