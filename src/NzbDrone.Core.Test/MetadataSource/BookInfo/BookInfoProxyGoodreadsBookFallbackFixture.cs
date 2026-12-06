using System;
using System.Collections.Generic;
using System.Net;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Books;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.BookInfo;
using NzbDrone.Core.MetadataSource.Goodreads;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MetadataSource.BookInfo
{
    // When the metadata proxy can't fetch a book (e.g. Goodreads blocking it with 403), the book is
    // looked up on Goodreads directly. Goodreads' API takes an EDITION id there, while books are
    // known by their WORK id, and the two numbering spaces overlap - so the direct lookup must use
    // a known edition and check that it belongs to the work.
    [TestFixture]
    public class BookInfoProxyGoodreadsBookFallbackFixture : CoreTest<BookInfoProxy>
    {
        private const string WorkId = "70490015";
        private const string EditionId = "45714854";

        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IMetadataRequestBuilder>()
                .Setup(x => x.GetRequestBuilder())
                .Returns(new HttpRequestBuilder("http://proxy.invalid/{route}").CreateFactory());
        }

        private void GivenProxyResponds(HttpStatusCode status)
        {
            Mocker.GetMock<IHttpClient>()
                .Setup(x => x.Get(It.IsAny<HttpRequest>()))
                .Returns((HttpRequest request) => new HttpResponse(request, new HttpHeader(), string.Empty, status));
        }

        private void GivenGoodreadsEditionBelongsTo(string editionId, string workId)
        {
            Mocker.GetMock<IGoodreadsProxy>()
                .Setup(x => x.GetBookInfo(editionId))
                .Returns(new Book
                {
                    ForeignBookId = workId,
                    Title = "The Hunting Wives",
                    AuthorMetadata = new AuthorMetadata { ForeignAuthorId = "17151210", Name = "May Cobb" },
                    Editions = new List<Edition> { new Edition { ForeignEditionId = editionId, Monitored = true } }
                });
        }

        [TestCase("goodreads")]
        [TestCase("goodreads-proxy")]
        public void should_use_the_known_edition_when_the_proxy_is_blocked(string metadataSource)
        {
            GivenProxyResponds(HttpStatusCode.Forbidden);
            GivenGoodreadsEditionBelongsTo(EditionId, WorkId);

            var result = Subject.GetBookInfo(WorkId, metadataSource, EditionId);

            result.Item1.Should().Be("17151210");
            result.Item2.ForeignBookId.Should().Be(WorkId);
            result.Item2.Editions.Value.Should().ContainSingle(e => e.ForeignEditionId == EditionId);
            result.Item3.Should().OnlyContain(a => a.MetadataSource == metadataSource);

            Mocker.GetMock<IGoodreadsProxy>()
                .Verify(x => x.GetBookInfo(WorkId), Times.Never());

            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_not_use_an_edition_that_belongs_to_another_work()
        {
            GivenProxyResponds(HttpStatusCode.Forbidden);
            GivenGoodreadsEditionBelongsTo(EditionId, "999");

            Action act = () => Subject.GetBookInfo(WorkId, "goodreads", EditionId);

            // Not BookNotFoundException: a refresh would take that to mean the book is gone.
            act.Should().Throw<BookInfoException>();

            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_not_ask_goodreads_for_the_work_id_as_if_it_were_an_edition()
        {
            GivenProxyResponds(HttpStatusCode.Forbidden);

            Action act = () => Subject.GetBookInfo(WorkId, "goodreads");

            act.Should().Throw<BookInfoException>();

            Mocker.GetMock<IGoodreadsProxy>()
                .Verify(x => x.GetBookInfo(It.IsAny<string>()), Times.Never());

            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_not_report_not_found_when_goodreads_direct_also_fails()
        {
            GivenProxyResponds(HttpStatusCode.Forbidden);

            Mocker.GetMock<IGoodreadsProxy>()
                .Setup(x => x.GetBookInfo(EditionId))
                .Throws(new BookNotFoundException(EditionId));

            Action act = () => Subject.GetBookInfo(WorkId, "goodreads", EditionId);

            act.Should().Throw<BookInfoException>();

            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_trust_a_not_found_from_the_proxy()
        {
            GivenProxyResponds(HttpStatusCode.NotFound);

            Action act = () => Subject.GetBookInfo(WorkId, "goodreads", EditionId);

            act.Should().Throw<BookNotFoundException>();

            Mocker.GetMock<IGoodreadsProxy>()
                .Verify(x => x.GetBookInfo(It.IsAny<string>()), Times.Never());
        }
    }
}
