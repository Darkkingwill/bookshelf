using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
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
    public class HardcoverProviderFixture : CoreTest<HardcoverProvider>
    {
        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IConfigService>()
                .Setup(x => x.GetMetadataProviderConfigs())
                .Returns(new List<MetadataProviderConfig>
                {
                    new MetadataProviderConfig { Key = "hardcover", Enabled = true, Settings = new Dictionary<string, string> { { "apiToken", "test" } } }
                });
        }

        private const string Book = @"{""data"":{""books"":[{
            ""id"": 438170, ""slug"": ""ex-heroes"", ""title"": ""Ex-Heroes"", ""description"": ""Zombies."", ""release_date"": ""2010-01-01"", ""rating"": null, ""ratings_count"": 0, ""pages"": null,
            ""image"": null,
            ""contributions"": [
                {""contribution"": ""Narrator"", ""author"": {""id"": 9, ""name"": ""Jay Snyder""}},
                {""contribution"": ""Author"", ""author"": {""id"": 77, ""name"": ""Peter Clines""}}],
            ""book_series"": [
                {""position"": 3, ""details"": ""3"", ""featured"": false, ""series"": {""name"": ""Zombie Collections""}},
                {""position"": 1, ""details"": ""1"", ""featured"": true, ""series"": {""name"": ""Ex-Heroes""}}],
            ""editions"": [
                {""asin"": ""B00GERMAN1"", ""isbn_13"": null, ""release_date"": null, ""language"": {""code3"": ""deu""}, ""publisher"": null, ""image"": null},
                {""asin"": null, ""isbn_13"": null, ""release_date"": null, ""language"": {""code3"": ""eng""}, ""publisher"": null, ""image"": null},
                {""asin"": ""B004Z1E7BS"", ""isbn_13"": null, ""release_date"": ""2011-05-10"", ""language"": {""code3"": ""eng""}, ""publisher"": {""name"": ""Audible Studios""}, ""image"": {""url"": ""https://example.com/cover.jpg""}}]
        }]}}";

        private HttpRequest _request;

        private void GivenResponse(string json, HttpStatusCode status = HttpStatusCode.OK)
        {
            Mocker.GetMock<IHttpClient>()
                .Setup(x => x.Execute(It.IsAny<HttpRequest>()))
                .Callback((HttpRequest r) => _request = r)
                .Returns((HttpRequest r) => new HttpResponse(r, new HttpHeader(), json, status));
        }

        // Hardcover leaves out what it doesn't know as an explicit null. One of those used to make the whole
        // result disappear from the search.
        [TestCase("\"pages\": null, \"release_year\": 2021, \"rating\": 4.1, \"image\": {}")]
        [TestCase("\"pages\": 300, \"release_year\": null, \"rating\": 4.1, \"image\": {}")]
        [TestCase("\"pages\": 300, \"release_year\": 2021, \"rating\": null, \"image\": {}")]
        [TestCase("\"pages\": 300, \"release_year\": 2021, \"rating\": 4.1, \"image\": null")]
        public void should_keep_a_search_result_with_unknown_fields(string fields)
        {
            GivenResponse("{\"data\":{\"search\":{\"results\":{\"hits\":[{\"document\":{\"id\":\"626398\",\"slug\":\"the-hunting-wives\",\"title\":\"The Hunting Wives\",\"author_names\":[\"May Cobb\"]," + fields + "}}]}}}}");

            Subject.SearchBooks("the hunting wives").Should().ContainSingle(x => x.Title == "The Hunting Wives" && x.Url == "https://hardcover.app/books/the-hunting-wives");
        }

        [Test]
        public void should_look_a_book_up_by_its_id()
        {
            GivenResponse(Book);

            var book = Subject.GetBookInfo("438170");

            Encoding.UTF8.GetString(_request.ContentData).Should().Contain("\"_eq\": 438170");

            book.Title.Should().Be("Ex-Heroes");
            book.Authors.Should().Equal("Peter Clines");
            book.AuthorForeignId.Should().Be("77");
            book.ReleaseDate.Should().Be(new DateTime(2010, 1, 1));
            book.Series.SeriesTitle.Should().Be("Ex-Heroes");
            book.Series.Position.Should().Be("1");
            book.CoverUrl.Should().Be("https://example.com/cover.jpg");
        }

        [Test]
        public void should_use_the_english_audiobook_edition()
        {
            GivenResponse(Book);

            var edition = Subject.GetBookInfo("438170").Editions.Should().ContainSingle().Subject;

            edition.Asin.Should().Be("B004Z1E7BS");
            edition.Language.Should().Be("eng");
            edition.Publisher.Should().Be("Audible Studios");
            edition.Format.Should().Be("Audiobook");
        }

        [Test]
        public void should_use_the_english_print_edition_when_no_audiobook_is_listed()
        {
            GivenResponse(@"{""data"":{""books"":[{""id"": 1010221, ""slug"": ""a-likeable-woman"", ""title"": ""A Likeable Woman"", ""editions"": [],
                ""print_editions"": [{""isbn_13"": ""9780593546796"", ""language"": {""code3"": ""eng""}, ""publisher"": {""name"": ""Berkley""}}]}]}}");

            Subject.GetBookInfo("1010221").Editions.Should()
                .ContainSingle(e => e.Isbn13 == "9780593546796" && e.Language == "eng" && e.Publisher == "Berkley" && e.Format == null);
        }

        [Test]
        public void should_say_not_found_only_when_hardcover_says_so()
        {
            GivenResponse("{\"data\":{\"books\":[]}}");
            Subject.GetBookInfo("1").Should().BeNull();
        }

        [TestCase("", HttpStatusCode.TooManyRequests)]
        [TestCase("", HttpStatusCode.Forbidden)]
        [TestCase("{\"errors\":[{\"message\":\"throttled\"}]}", HttpStatusCode.OK)]
        public void should_fail_when_hardcover_cannot_answer(string json, HttpStatusCode status)
        {
            GivenResponse(json, status);

            Action act = () => Subject.GetBookInfo("438170");

            act.Should().Throw<BookInfoException>();
        }
    }
}
