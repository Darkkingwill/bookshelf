using System;
using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.BookTests
{
    // Goodreads' own feed has no genres and no languages. Refreshing from it must not take them away.
    [TestFixture]
    public class RefreshKeepsKnownInfoFixture : CoreTest<RefreshBookService>
    {
        private Author _author;
        private Book _local;
        private Book _remote;
        private Edition _localEdition;
        private Edition _remoteEdition;

        [SetUp]
        public void Setup()
        {
            var metadata = new AuthorMetadata { Id = 5, ForeignAuthorId = "58", Name = "Joe Hill" };
            _author = new Author { Id = 1, AuthorMetadataId = 5, Metadata = metadata };

            _localEdition = new Edition { Id = 7, ForeignEditionId = "71", Title = "NOS4A2", Language = "eng", Asin = "0062200577", PageCount = 692, Monitored = true };
            _remoteEdition = new Edition { ForeignEditionId = "71", Title = "NOS4A2", Publisher = "William Morrow" };
            _local = GivenBook(3, _localEdition);
            _remote = GivenBook(0, _remoteEdition);
            _local.Genres = new List<string> { "Horror" };
            _local.ReleaseDate = new DateTime(2013, 4, 30, 0, 0, 0, DateTimeKind.Utc);

            Mocker.GetMock<IBookService>().Setup(x => x.GetBook(3)).Returns(_local);
            Mocker.GetMock<IMediaFileService>().Setup(x => x.GetFilesByEdition(It.IsAny<int>())).Returns(new List<BookFile>());
            Mocker.GetMock<IEditionService>().Setup(x => x.GetEditionsForRefresh(3, It.IsAny<List<string>>())).Returns(() => new List<Edition> { _localEdition });
        }

        private Book GivenBook(int id, Edition edition)
        {
            return new Book
            {
                Id = id,
                ForeignBookId = "21408527",
                Title = "NOS4A2",
                CleanTitle = "nos4a2",
                AuthorMetadataId = 5,
                AuthorMetadata = _author.Metadata.Value,
                Author = _author,
                Editions = new List<Edition> { edition }
            };
        }

        private void Refresh()
        {
            Subject.RefreshBookInfo(_local, new List<Book> { _remote }, _author, false);
        }

        [Test]
        public void should_keep_what_the_source_leaves_out_of_a_book()
        {
            Refresh();

            _local.Genres.Should().Equal("Horror");
            _local.ReleaseDate.Should().Be(new DateTime(2013, 4, 30, 0, 0, 0, DateTimeKind.Utc));
        }

        [Test]
        public void should_still_take_what_the_source_does_say()
        {
            _remote.Genres = new List<string> { "Fantasy", "Horror" };

            Refresh();

            _local.Genres.Should().Equal("Fantasy", "Horror");
        }

        [Test]
        public void should_keep_what_the_source_leaves_out_of_an_edition()
        {
            Refresh();

            _remoteEdition.Language.Should().Be("eng");
            _remoteEdition.Asin.Should().Be("0062200577");
            _remoteEdition.PageCount.Should().Be(692);
            _remoteEdition.Publisher.Should().Be("William Morrow");
        }

        [Test]
        public void should_not_give_another_edition_the_details_of_this_one()
        {
            _remoteEdition.ForeignEditionId = "72";

            Refresh();

            _remoteEdition.Language.Should().BeNull();
            _remoteEdition.Asin.Should().BeNull();
        }
    }
}
