using System.Collections.Generic;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MusicTests
{
    [TestFixture]
    public class RefreshSeriesServiceFixture : CoreTest<RefreshSeriesService>
    {
        private Author _author;

        [SetUp]
        public void Setup()
        {
            _author = Builder<Author>.CreateNew()
                .With(a => a.Series = new List<Series>())
                .Build();

            Mocker.GetMock<IBookService>()
                .Setup(s => s.GetBooksByAuthorMetadataId(It.IsAny<int>()))
                .Returns(new List<Book>());

            Mocker.GetMock<ISeriesService>()
                .Setup(s => s.FindById(It.IsAny<List<string>>()))
                .Returns(new List<Series>());
        }

        [Test]
        public void should_not_delete_existing_series_when_metadata_source_returns_none()
        {
            var existingSeries = Builder<Series>.CreateListOfSize(2).BuildList();

            Mocker.GetMock<ISeriesService>()
                .Setup(s => s.GetByAuthorMetadataId(It.IsAny<int>()))
                .Returns(existingSeries);

            var result = Subject.RefreshSeriesInfo(_author.AuthorMetadataId, new List<Series>(), _author, false, false, null);

            result.Should().BeFalse();

            Mocker.GetMock<ISeriesBookLinkService>()
                .Verify(s => s.DeleteMany(It.IsAny<List<SeriesBookLink>>()), Times.Never());

            Mocker.GetMock<ISeriesService>()
                .Verify(s => s.Delete(It.IsAny<int>()), Times.Never());

            ExceptionVerification.ExpectedWarns(1);
        }

        private static SeriesBookLink Link(int id, int seriesId, Book book, string position)
        {
            return new SeriesBookLink { Id = id, SeriesId = seriesId, BookId = book.Id, Book = book, Position = position };
        }

        // The author has one series with two books and one with a single book. The source lists only the first book.
        private List<SeriesBookLink> RefreshWithOneOfThreeBooksListed(string metadataSource)
        {
            var books = new List<Book>
            {
                new Book { Id = 1, ForeignBookId = "11" },
                new Book { Id = 2, ForeignBookId = "12" },
                new Book { Id = 3, ForeignBookId = "13" }
            };
            var first = new Series { Id = 1, ForeignSeriesId = "a", Title = "Locke & Key" };
            var second = new Series { Id = 2, ForeignSeriesId = "b", Title = "NOS4A2" };
            var remote = new Series { ForeignSeriesId = "a", Title = "Locke & Key" };
            remote.LinkItems = new List<SeriesBookLink> { Link(0, 0, books[0], "1") };

            _author.Metadata = new AuthorMetadata { ForeignAuthorId = "5", MetadataSource = metadataSource };
            _author.Series = new List<Series> { remote };

            Mocker.GetMock<IBookService>().Setup(s => s.GetBooksByAuthorMetadataId(It.IsAny<int>())).Returns(books);
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetByAuthorMetadataId(It.IsAny<int>())).Returns(new List<Series> { first, second });
            Mocker.GetMock<ISeriesBookLinkService>().Setup(s => s.GetLinksBySeries(It.IsAny<int>())).Returns(new List<SeriesBookLink>());
            Mocker.GetMock<ISeriesBookLinkService>().Setup(s => s.GetLinksBySeriesAndAuthor(1, "5"))
                .Returns(() => new List<SeriesBookLink> { Link(1, 1, books[0], "1"), Link(2, 1, books[1], "2") });
            Mocker.GetMock<ISeriesBookLinkService>().Setup(s => s.GetLinksBySeriesAndAuthor(2, "5"))
                .Returns(() => new List<SeriesBookLink> { Link(3, 2, books[2], "1") });

            var deleted = new List<SeriesBookLink>();
            Mocker.GetMock<ISeriesBookLinkService>().Setup(s => s.DeleteMany(It.IsAny<List<SeriesBookLink>>())).Callback<List<SeriesBookLink>>(deleted.AddRange);
            Mocker.SetConstant<IRefreshSeriesBookLinkService>(new RefreshSeriesBookLinkService(Mocker.GetMock<ISeriesBookLinkService>().Object, TestLogger));

            Subject.RefreshSeriesInfo(_author.AuthorMetadataId, _author.Series.Value, _author, false, false, null);

            return deleted;
        }

        [Test]
        public void should_keep_series_and_books_that_goodreads_own_feed_leaves_out()
        {
            RefreshWithOneOfThreeBooksListed("goodreads").Should().BeEmpty();

            Mocker.GetMock<ISeriesService>().Verify(s => s.Delete(It.IsAny<int>()), Times.Never());
        }

        [Test]
        public void should_remove_series_and_books_that_the_proxy_no_longer_lists()
        {
            RefreshWithOneOfThreeBooksListed("goodreads-proxy").ConvertAll(x => x.Id).Should().BeEquivalentTo(new[] { 2, 3 });

            Mocker.GetMock<ISeriesService>().Verify(s => s.Delete(2), Times.Once());

            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_refresh_normally_when_metadata_source_returns_no_series_and_none_existed()
        {
            Mocker.GetMock<ISeriesService>()
                .Setup(s => s.GetByAuthorMetadataId(It.IsAny<int>()))
                .Returns(new List<Series>());

            var result = Subject.RefreshSeriesInfo(_author.AuthorMetadataId, new List<Series>(), _author, false, false, null);

            Mocker.GetMock<ISeriesBookLinkService>()
                .Verify(s => s.DeleteMany(It.IsAny<List<SeriesBookLink>>()), Times.Never());
        }
    }
}
