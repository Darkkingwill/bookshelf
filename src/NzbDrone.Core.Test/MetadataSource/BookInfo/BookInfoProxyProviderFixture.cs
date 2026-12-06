using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Books;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.BookInfo;
using NzbDrone.Core.MetadataSource.Goodreads;
using NzbDrone.Core.MetadataSource.Providers;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MetadataSource.BookInfo
{
    // Books and authors that come from Hardcover or Audible instead of Goodreads.
    [TestFixture]
    public class BookInfoProxyProviderFixture : CoreTest<BookInfoProxy>
    {
        private Mock<IMetadataProviderService> _providers;

        [SetUp]
        public void Setup()
        {
            _providers = Mocker.GetMock<IMetadataProviderService>();

            Mocker.GetMock<IMetadataRequestBuilder>()
                .Setup(x => x.GetRequestBuilder())
                .Returns(new HttpRequestBuilder("http://proxy.invalid/{route}").CreateFactory());
        }

        private static MetadataBookResult HuntingWives()
        {
            return new MetadataBookResult
            {
                Title = "The Hunting Wives",
                Authors = new List<string> { "May Cobb" },
                AuthorForeignId = "235490",
                ReleaseDate = new DateTime(2021, 5, 18),
                Series = new MetadataSeriesLink { SeriesTitle = "Maple Street", Position = "1.5" },
                Editions = new List<MetadataEditionResult> { new MetadataEditionResult { Asin = "0593346564", Language = "eng", Format = "Audiobook" } }
            };
        }

        private static Author LibraryAuthor(string foreignId)
        {
            return new Author { Id = 763, AuthorMetadataId = 9, Metadata = new AuthorMetadata { Id = 9, ForeignAuthorId = foreignId, Name = "May Cobb", MetadataSource = "goodreads-proxy" } };
        }

        [Test]
        public void should_get_a_book_from_the_provider_its_id_names()
        {
            _providers.Setup(x => x.GetBookInfo("hardcover", "626398")).Returns(HuntingWives());

            var result = Subject.GetBookInfo("hardcover:626398", "goodreads", "hardcover:626398");

            result.Item1.Should().Be("hardcover:author:235490");
            result.Item2.ReleaseDate.Should().Be(new DateTime(2021, 5, 18));
            result.Item2.Editions.Value.Should().ContainSingle(e => e.ForeignEditionId == "hardcover:626398" && e.Monitored && e.Asin == "0593346564" && e.Language == "eng");
            result.Item2.SeriesLinks.Value.Should().ContainSingle(l => l.Series.Value.Title == "Maple Street" && l.Position == "1.5");
            result.Item3.Should().ContainSingle(a => a.ForeignAuthorId == "hardcover:author:235490" && a.Name == "May Cobb" && a.NameLastFirst == "Cobb, May");
        }

        [Test]
        public void should_use_the_author_already_in_the_library()
        {
            _providers.Setup(x => x.GetBookInfo("hardcover", "626398")).Returns(HuntingWives());
            Mocker.GetMock<IAuthorService>().Setup(x => x.FindByName("May Cobb")).Returns(LibraryAuthor("17151210"));

            Subject.GetBookInfo("hardcover:626398").Item1.Should().Be("17151210");
        }

        [Test]
        public void should_not_say_a_book_is_gone_when_the_provider_is_down()
        {
            _providers.Setup(x => x.GetBookInfo("hardcover", "626398")).Throws(new HttpRequestException("down"));

            Action act = () => Subject.GetBookInfo("hardcover:626398");

            act.Should().Throw<BookInfoException>();
        }

        [Test]
        public void should_look_a_provider_author_up_without_asking_the_proxy()
        {
            _providers.Setup(x => x.GetAuthorInfo("hardcover", "235490")).Returns(new MetadataAuthorResult { ForeignId = "235490", Name = "May Cobb", Description = "Writes thrillers." });

            var author = Subject.GetAuthorInfo("hardcover:author:235490", false, "hardcover");

            author.Metadata.Value.ForeignAuthorId.Should().Be("hardcover:author:235490");
            author.Metadata.Value.Overview.Should().Be("Writes thrillers.");
            author.Books.Value.Should().BeEmpty();

            Mocker.GetMock<IHttpClient>().Verify(x => x.Get(It.IsAny<HttpRequest>()), Times.Never());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_keep_a_library_author_the_provider_cannot_look_up(bool down)
        {
            var setup = _providers.Setup(x => x.GetAuthorInfo("audible", "may-cobb"));

            if (down)
            {
                setup.Throws(new BookInfoException("down"));
            }
            else
            {
                setup.Returns((MetadataAuthorResult)null);
            }

            Mocker.GetMock<IAuthorService>().Setup(x => x.FindById("audible:author:may-cobb")).Returns(LibraryAuthor("audible:author:may-cobb"));

            Subject.GetAuthorInfo("audible:author:may-cobb", true, "audible").Metadata.Value.Name.Should().Be("May Cobb");

            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_show_a_provider_result_as_owned_when_the_book_is_in_the_library()
        {
            _providers.Setup(x => x.SearchBooks("hardcover", "hunting wives"))
                .Returns(new List<MetadataSearchResult> { new MetadataSearchResult { ProviderKey = "hardcover", ForeignId = "626398", Title = "The Hunting Wives", Authors = new List<string> { "May Cobb" } } });

            Mocker.GetMock<IAuthorService>().Setup(x => x.FindByName("May Cobb")).Returns(LibraryAuthor("17151210"));
            Mocker.GetMock<IBookService>().Setup(x => x.FindByTitle(9, "The Hunting Wives")).Returns(new Book { Id = 15229, ForeignBookId = "70490015", TitleSlug = "70490015" });

            var book = Subject.SearchForNewEntity("hunting wives", "hardcover").OfType<Book>().Should().ContainSingle().Subject;

            book.Id.Should().Be(15229);
            book.ForeignBookId.Should().Be("70490015");
        }

        // The search page links every result to its page.
        [Test]
        public void should_link_provider_results_to_the_providers_page()
        {
            _providers.Setup(x => x.SearchBooks("hardcover", "hunting wives"))
                .Returns(new List<MetadataSearchResult> { new MetadataSearchResult { ProviderKey = "hardcover", ForeignId = "626398", Title = "The Hunting Wives", Url = "https://hardcover.app/books/the-hunting-wives", Authors = new List<string> { "May Cobb" } } });

            var book = Subject.SearchForNewEntity("hunting wives", "hardcover").OfType<Book>().Should().ContainSingle().Subject;

            book.Links.Should().ContainSingle(l => l.Url == "https://hardcover.app/books/the-hunting-wives" && l.Name == "Hardcover");
            book.Editions.Value.Single().Links.Should().ContainSingle(l => l.Url == "https://hardcover.app/books/the-hunting-wives");
        }

        private void GivenProxyCanOnlySearch(params (int BookId, int WorkId)[] hits)
        {
            Mocker.GetMock<IGoodreadsSearchProxy>()
                .Setup(x => x.Search(It.IsAny<string>()))
                .Returns(hits.Select(h => new SearchJsonResource { BookId = h.BookId, WorkId = h.WorkId }).ToList());

            Mocker.GetMock<IHttpClient>()
                .Setup(x => x.Post<BulkBookResource>(It.IsAny<HttpRequest>()))
                .Throws(new HttpException(new HttpResponse(new HttpRequest("http://proxy.invalid"), new HttpHeader(), string.Empty, HttpStatusCode.Forbidden)));
        }

        private void GivenGoodreadsBook(string editionId, string workId, string title)
        {
            Mocker.GetMock<IGoodreadsProxy>()
                .Setup(x => x.GetBookInfo(editionId))
                .Returns(new Book
                {
                    ForeignBookId = workId,
                    Title = title,
                    AuthorMetadata = new AuthorMetadata { ForeignAuthorId = "17151210", Name = "May Cobb" },
                    Editions = new List<Edition> { new Edition { ForeignEditionId = editionId, Monitored = true } }
                });
        }

        [Test]
        public void should_get_found_books_from_goodreads_when_the_proxy_cannot_fetch_them()
        {
            GivenProxyCanOnlySearch((45714854, 70490015), (2, 20));
            GivenGoodreadsBook("45714854", "70490015", "The Hunting Wives");
            GivenGoodreadsBook("2", "999", "Some other book");

            var books = Subject.SearchForNewBook("the hunting wives", null, false);

            books.Should().ContainSingle(b => b.ForeignBookId == "70490015");
            books[0].Author.Value.Metadata.Value.MetadataSource.Should().Be("goodreads");
            _providers.Verify(x => x.SearchBooks(It.IsAny<string>()), Times.Never());

            ExceptionVerification.IgnoreWarns();
        }

        [TestCase("hardcover:626398", 15229)]
        [TestCase("123", 0)]
        public void should_show_a_goodreads_result_as_owned_when_it_was_added_from_a_provider(string libraryId, int expectedId)
        {
            GivenProxyCanOnlySearch((45714854, 70490015));
            GivenGoodreadsBook("45714854", "70490015", "The Hunting Wives");

            Mocker.GetMock<IAuthorService>().Setup(x => x.FindByName("May Cobb")).Returns(LibraryAuthor("hardcover:author:235490"));
            Mocker.GetMock<IBookService>().Setup(x => x.FindByTitle(9, "The Hunting Wives")).Returns(new Book { Id = 15229, ForeignBookId = libraryId, TitleSlug = "slug" });

            var results = Subject.SearchForNewEntity("the hunting wives");

            results.OfType<Book>().Should().ContainSingle().Which.Id.Should().Be(expectedId);
            results.OfType<Author>().Should().ContainSingle().Which.Id.Should().Be(expectedId == 0 ? 0 : 763);

            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_stop_asking_goodreads_once_it_refuses_and_use_the_providers()
        {
            GivenProxyCanOnlySearch((1, 10), (2, 20), (3, 30));

            Mocker.GetMock<IGoodreadsProxy>()
                .Setup(x => x.GetBookInfo(It.IsAny<string>()))
                .Throws(new GoodreadsRateLimitedException(new HttpRequest("http://goodreads.invalid")));

            _providers.Setup(x => x.SearchBooks("the hunting wives"))
                .Returns(new List<MetadataSearchResult> { new MetadataSearchResult { ProviderKey = "hardcover", ForeignId = "626398", Title = "The Hunting Wives", Authors = new List<string> { "May Cobb" } } });

            Subject.SearchForNewBook("the hunting wives", null, false).Should().ContainSingle(b => b.ForeignBookId == "hardcover:626398");

            Mocker.GetMock<IGoodreadsProxy>().Verify(x => x.GetBookInfo(It.IsAny<string>()), Times.Once());

            ExceptionVerification.IgnoreWarns();
        }

        // Goodreads finds a book for nearly any words, so "found something" is not "found it".
        [TestCase("the hunting wives may cobb", false)]
        [TestCase("hunting wives", false)]
        [TestCase("all the little houses", true)]
        public void should_also_ask_the_providers_when_goodreads_only_found_other_books(string query, bool asked)
        {
            GivenProxyCanOnlySearch((45714854, 70490015), (2, 20));
            GivenGoodreadsBook("45714854", "70490015", "The Hunting Wives");

            _providers.Setup(x => x.SearchBooks(query))
                .Returns(new List<MetadataSearchResult> { new MetadataSearchResult { ProviderKey = "hardcover", ForeignId = "2024006", Title = "All the Little Houses", Authors = new List<string> { "May Cobb" } } });

            var books = Subject.SearchForNewEntity(query).OfType<Book>().Select(b => b.ForeignBookId);

            books.Should().Equal(asked ? new[] { "70490015", "hardcover:2024006" } : new[] { "70490015" });

            ExceptionVerification.IgnoreWarns();
        }
    }
}
