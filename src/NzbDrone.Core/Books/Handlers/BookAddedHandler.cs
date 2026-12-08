using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Books.Commands;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Books
{
    public class BookAddedHandler : IHandleAsync<BookAddedEvent>
    {
        private readonly IBookService _bookService;
        private readonly IBookAddedService _bookAddedService;
        private readonly IFillMissingBookInfo _fillMissingBookInfo;
        private readonly IMapCoversToLocal _mediaCoverService;
        private readonly IConfigService _configService;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly IEventAggregator _eventAggregator;

        public BookAddedHandler(IBookService bookService,
                                IBookAddedService bookAddedService,
                                IFillMissingBookInfo fillMissingBookInfo,
                                IMapCoversToLocal mediaCoverService,
                                IConfigService configService,
                                IManageCommandQueue commandQueueManager,
                                IEventAggregator eventAggregator)
        {
            _bookService = bookService;
            _bookAddedService = bookAddedService;
            _fillMissingBookInfo = fillMissingBookInfo;
            _mediaCoverService = mediaCoverService;
            _configService = configService;
            _commandQueueManager = commandQueueManager;
            _eventAggregator = eventAggregator;
        }

        public void HandleAsync(BookAddedEvent message)
        {
            if (!message.DoRefresh)
            {
                return;
            }

            var book = message.Book;
            var author = book.Author.Value;

            // Before anything else, so that an import finds it all and a refresh doesn't save the book at the same time.
            _fillMissingBookInfo.Fill(book.Id);

            // A new author still needs their own details, and the refresh leads to the add options being applied.
            if (author.AddOptions != null || _bookService.GetBooksByAuthor(author.Id).All(x => x.Id == book.Id))
            {
                _commandQueueManager.Push(new RefreshAuthorCommand(author.Id, true));
                return;
            }

            // The book was added with everything its source knows. Refreshing the author would also rewrite their other
            // books, and a source that knows less than the one they came from takes away series, genres and languages.
            // So do only what the new book needs: match files that are already there, start the search if it was
            // asked for (the end of the scan does that) and get the cover.
            if (_configService.RescanAfterRefresh == RescanAfterRefreshType.Always)
            {
                _commandQueueManager.Push(new RescanFoldersCommand(new List<string> { author.Path }, FilterFilesType.Matched, false, new List<int> { author.Id }));
            }
            else
            {
                _bookAddedService.SearchForRecentlyAdded(author.Id);
            }

            _mediaCoverService.EnsureBookCovers(book);
            _eventAggregator.PublishEvent(new BookUpdatedEvent(_bookService.GetBook(book.Id)));
        }
    }
}
