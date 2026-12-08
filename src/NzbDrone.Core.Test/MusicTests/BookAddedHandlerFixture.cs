using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Commands;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MusicTests
{
    [TestFixture]
    public class BookAddedHandlerFixture : CoreTest<BookAddedHandler>
    {
        private Author _author;
        private Book _book;

        [SetUp]
        public void Setup()
        {
            _author = new Author { Id = 163, Path = "/media/audiobooks/Joe Hill" };
            _book = new Book { Id = 2, Author = _author };

            Mocker.GetMock<IConfigService>().SetupGet(c => c.RescanAfterRefresh).Returns(RescanAfterRefreshType.Always);
            Mocker.GetMock<IBookService>().Setup(s => s.GetBook(_book.Id)).Returns(_book);
            GivenBooks(1, _book.Id);
        }

        [Test]
        public void should_leave_the_other_books_of_the_author_alone()
        {
            Subject.HandleAsync(new BookAddedEvent(_book));

            VerifyAuthorRefresh(Times.Never());
        }

        [Test]
        public void should_scan_the_author_folder_and_get_the_cover_for_a_book_of_a_known_author()
        {
            Subject.HandleAsync(new BookAddedEvent(_book));

            Mocker.GetMock<IManageCommandQueue>().Verify(
                q => q.Push(
                    It.Is<RescanFoldersCommand>(c => c.Folders.Single() == _author.Path && c.AuthorIds.Single() == _author.Id && !c.AddNewAuthors),
                    It.IsAny<CommandPriority>(),
                    It.IsAny<CommandTrigger>()),
                Times.Once());
            Mocker.GetMock<IMapCoversToLocal>().Verify(c => c.EnsureBookCovers(_book), Times.Once());
            Mocker.GetMock<IEventAggregator>().Verify(e => e.PublishEvent(It.Is<BookUpdatedEvent>(b => b.Book == _book)), Times.Once());

            // The end of the scan starts the search.
            Mocker.GetMock<IBookAddedService>().Verify(s => s.SearchForRecentlyAdded(It.IsAny<int>()), Times.Never());
        }

        [TestCase(RescanAfterRefreshType.Never)]
        [TestCase(RescanAfterRefreshType.AfterManual)]
        public void should_start_the_search_itself_when_there_is_no_scan(RescanAfterRefreshType rescan)
        {
            Mocker.GetMock<IConfigService>().SetupGet(c => c.RescanAfterRefresh).Returns(rescan);

            Subject.HandleAsync(new BookAddedEvent(_book));

            Mocker.GetMock<IBookAddedService>().Verify(s => s.SearchForRecentlyAdded(_author.Id), Times.Once());
            Mocker.GetMock<IManageCommandQueue>().Verify(
                q => q.Push(It.IsAny<RescanFoldersCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()),
                Times.Never());
        }

        [Test]
        public void should_fill_in_missing_info_before_the_author_is_refreshed()
        {
            var calls = new List<string>();

            GivenBooks(_book.Id);
            Mocker.GetMock<IFillMissingBookInfo>().Setup(s => s.Fill(_book.Id)).Callback(() => calls.Add("fill"));
            Mocker.GetMock<IManageCommandQueue>()
                .Setup(q => q.Push(It.IsAny<RefreshAuthorCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()))
                .Callback(() => calls.Add("refresh"));

            Subject.HandleAsync(new BookAddedEvent(_book));

            calls.Should().Equal("fill", "refresh");
        }

        [Test]
        public void should_refresh_an_author_with_no_other_books()
        {
            GivenBooks(_book.Id);

            Subject.HandleAsync(new BookAddedEvent(_book));

            VerifyAuthorRefresh(Times.Once());
        }

        [Test]
        public void should_refresh_an_author_who_was_only_just_added()
        {
            _author.AddOptions = new AddAuthorOptions();

            Subject.HandleAsync(new BookAddedEvent(_book));

            VerifyAuthorRefresh(Times.Once());
        }

        [Test]
        public void should_do_nothing_when_no_refresh_is_wanted()
        {
            Subject.HandleAsync(new BookAddedEvent(_book, false));

            VerifyAuthorRefresh(Times.Never());
            Mocker.GetMock<IMapCoversToLocal>().Verify(c => c.EnsureBookCovers(It.IsAny<Book>()), Times.Never());
        }

        private void GivenBooks(params int[] ids)
        {
            Mocker.GetMock<IBookService>()
                .Setup(s => s.GetBooksByAuthor(_author.Id))
                .Returns(ids.Select(id => new Book { Id = id }).ToList());
        }

        private void VerifyAuthorRefresh(Times times)
        {
            Mocker.GetMock<IManageCommandQueue>().Verify(
                q => q.Push(It.Is<RefreshAuthorCommand>(c => c.AuthorId == _author.Id && c.IsNewAuthor), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()),
                times);
        }
    }
}
