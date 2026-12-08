using System;
using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.BookTests
{
    // A book added from Hardcover or Audible to an author whose book list comes from Goodreads is never in that
    // list by id. Matching it by the start of its title merged it into another book of the same series.
    [TestFixture]
    public class RefreshProviderBookFixture : CoreTest<RefreshBookService>
    {
        private AuthorMetadata _metadata;
        private Author _author;

        [SetUp]
        public void Setup()
        {
            _metadata = new AuthorMetadata { Id = 5, ForeignAuthorId = "58", Name = "Frank Herbert", MetadataSource = "goodreads-proxy" };
            _author = new Author { Id = 1, AuthorMetadataId = 5, Metadata = _metadata, Books = new List<Book>(), Series = new List<Series>() };

            Mocker.GetMock<IMediaFileService>().Setup(x => x.GetFilesByBook(It.IsAny<int>())).Returns(new List<BookFile>());
            Mocker.GetMock<IEditionService>().Setup(x => x.GetEditionsForRefresh(It.IsAny<int>(), It.IsAny<List<string>>())).Returns(new List<Edition>());
            Mocker.GetMock<IProvideAuthorInfo>().Setup(x => x.GetAuthorInfo("58", true, It.IsAny<string>(), It.IsAny<bool>())).Returns(_author);
        }

        private Book GivenBook(int id, string foreignId, string title)
        {
            return new Book
            {
                Id = id,
                ForeignBookId = foreignId,
                Title = title,
                CleanTitle = title.ToLower().Replace(" ", ""),
                AuthorMetadataId = 5,
                AuthorMetadata = _metadata,
                Author = _author,
                AddOptions = new AddBookOptions { AddType = BookAddType.Manual },
                Editions = new List<Edition>()
            };
        }

        [Test]
        public void should_not_merge_a_provider_book_into_one_whose_title_it_starts_with()
        {
            var dune = GivenBook(1, "3634639", "Dune");
            var messiah = GivenBook(2, "hardcover:312460", "Dune Messiah");

            Mocker.GetMock<IBookService>().Setup(x => x.FindById("3634639")).Returns(dune);
            Mocker.GetMock<IProvideBookInfo>()
                .Setup(x => x.GetBookInfo("hardcover:312460", It.IsAny<string>(), It.IsAny<string>()))
                .Returns(Tuple.Create("58", GivenBook(0, "hardcover:312460", "Dune Messiah"), new List<AuthorMetadata> { _metadata }));

            Subject.RefreshBookInfo(new List<Book> { messiah }, new List<Book> { GivenBook(0, "3634639", "Dune") }, _author, true, false, null);

            messiah.ForeignBookId.Should().Be("hardcover:312460");
            messiah.Title.Should().Be("Dune Messiah");
            Mocker.GetMock<IBookService>().Verify(x => x.DeleteMany(It.IsAny<List<Book>>()), Times.Never());
            Mocker.GetMock<IBookService>().Verify(x => x.DeleteBook(It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never());
        }
    }
}
