using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Books.Commands;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.History;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.Providers;
using NzbDrone.Core.RootFolders;

namespace NzbDrone.Core.Books
{
    public interface IRefreshBookService
    {
        bool RefreshBookInfo(Book book, List<Book> remoteBooks, Author remoteData, bool forceUpdateFileTags);
        bool RefreshBookInfo(List<Book> books, List<Book> remoteBooks, Author remoteData, bool forceBookRefresh, bool forceUpdateFileTags, DateTime? lastUpdate);
    }

    public class RefreshBookService : RefreshEntityServiceBase<Book, Edition>,
        IRefreshBookService,
        IExecute<RefreshBookCommand>,
        IExecute<BulkRefreshBookCommand>
    {
        private readonly IBookService _bookService;
        private readonly IAuthorService _authorService;
        private readonly IRootFolderService _rootFolderService;
        private readonly IAddAuthorService _addAuthorService;
        private readonly IEditionService _editionService;
        private readonly IProvideAuthorInfo _authorInfo;
        private readonly IProvideBookInfo _bookInfo;
        private readonly IRefreshEditionService _refreshEditionService;
        private readonly IMediaFileService _mediaFileService;
        private readonly IHistoryService _historyService;
        private readonly IEventAggregator _eventAggregator;
        private readonly ICheckIfBookShouldBeRefreshed _checkIfBookShouldBeRefreshed;
        private readonly IMapCoversToLocal _mediaCoverService;
        private readonly IFillMissingBookInfo _fillMissingBookInfo;
        private readonly Logger _logger;

        public RefreshBookService(IBookService bookService,
                                  IAuthorService authorService,
                                  IRootFolderService rootFolderService,
                                  IAddAuthorService addAuthorService,
                                  IEditionService editionService,
                                  IAuthorMetadataService authorMetadataService,
                                  IProvideAuthorInfo authorInfo,
                                  IProvideBookInfo bookInfo,
                                  IRefreshEditionService refreshEditionService,
                                  IMediaFileService mediaFileService,
                                  IHistoryService historyService,
                                  IEventAggregator eventAggregator,
                                  ICheckIfBookShouldBeRefreshed checkIfBookShouldBeRefreshed,
                                  IMapCoversToLocal mediaCoverService,
                                  IFillMissingBookInfo fillMissingBookInfo,
                                  Logger logger)
        : base(logger, authorMetadataService)
        {
            _bookService = bookService;
            _authorService = authorService;
            _rootFolderService = rootFolderService;
            _addAuthorService = addAuthorService;
            _editionService = editionService;
            _authorInfo = authorInfo;
            _bookInfo = bookInfo;
            _refreshEditionService = refreshEditionService;
            _mediaFileService = mediaFileService;
            _historyService = historyService;
            _eventAggregator = eventAggregator;
            _checkIfBookShouldBeRefreshed = checkIfBookShouldBeRefreshed;
            _mediaCoverService = mediaCoverService;
            _fillMissingBookInfo = fillMissingBookInfo;
            _logger = logger;
        }

        private Author GetSkyhookData(Book book)
        {
            try
            {
                var metadataSource = book.Author.Value.Metadata.Value.MetadataSource;
                var tuple = _bookInfo.GetBookInfo(book.ForeignBookId, metadataSource);
                var author = _authorInfo.GetAuthorInfo(tuple.Item1, true, metadataSource);
                var newbook = tuple.Item2;

                newbook.Author = author;
                newbook.AuthorMetadata = author.Metadata.Value;
                newbook.AuthorMetadataId = book.AuthorMetadataId;
                newbook.AuthorMetadata.Value.Id = book.AuthorMetadataId;

                author.Books = new List<Book> { newbook };
                return author;
            }
            catch (BookNotFoundException)
            {
                _logger.Error($"Could not find book with id {book.ForeignBookId}");
            }

            return null;
        }

        protected override RemoteData GetRemoteData(Book local, List<Book> remote, Author data)
        {
            var result = new RemoteData();

            var book = remote.SingleOrDefault(x => x.ForeignBookId == local.ForeignBookId);

            // If the author's pinned Metadata Source changed since this book was last refreshed,
            // its ForeignBookId is still in the OLD source's id space and will never match the
            // newly fetched remote list by id alone - every existing book would otherwise fall
            // through to the per-book GetSkyhookData lookup below using an id the new source has
            // never heard of, fail with "not found", and (since nothing re-links it) break series
            // matching downstream too. Fall back to matching by clean title - both sides go
            // through the same title-cleaning normalization - so the book gets re-identified
            // under the new source. UseMetadataFrom copies the new ForeignBookId onto the local
            // record once matched, so this fallback only bites once per book, right after a
            // source switch.
            //
            // Exact clean-title equality alone isn't enough: confirmed live that a book added
            // under a legacy source can have extra text baked into its stored title that the new
            // source's clean title doesn't carry - e.g. local "Zfinity: Zombie Rules" (the series
            // name appended) vs Goodreads' plain "Zfinity", or local "Orphan X: A Novel" vs plain
            // "Orphan X". Neither is a real title difference, just a legacy naming convention, so
            // fall back further to a prefix match (one clean title starts with the other) before
            // giving up and treating it as gone.
            //
            // A book added from another provider is the exception: its id isn't an outdated one, and it is missing
            // from the list because Goodreads doesn't know it or the metadata profile left it out. A prefix match
            // would then merge "Dune Messiah" into "Dune" and delete it, so only the same title counts.
            if (book == null)
            {
                book = remote.FirstOrDefault(x => x.CleanTitle == local.CleanTitle);
            }

            if (book == null && !ProviderForeignId.IsProviderId(local.ForeignBookId))
            {
                book = remote.FirstOrDefault(x =>
                        x.CleanTitle.IsNotNullOrWhiteSpace() && local.CleanTitle.IsNotNullOrWhiteSpace() &&
                        (x.CleanTitle.StartsWith(local.CleanTitle) || local.CleanTitle.StartsWith(x.CleanTitle)));
            }

            if (book == null && ShouldDelete(local))
            {
                return result;
            }

            if (book == null)
            {
                data = GetSkyhookData(local);
                book = data?.Books?.Value?.SingleOrDefault(x => x.ForeignBookId == local.ForeignBookId);
            }

            result.Entity = book;
            if (result.Entity != null)
            {
                result.Entity.Id = local.Id;
            }

            return result;
        }

        protected override void EnsureNewParent(Book local, Book remote)
        {
            // Make sure the appropriate author exists (it could be that an book changes parent)
            // The authorMetadata entry will be in the db but make sure a corresponding author is too
            // so that the book doesn't just disappear.

            // GetSkyhookData pins a separately-fetched book to the local author's metadata id, so the
            // book stays where it is even when the source credits someone else (typically a mis-matched
            // book, e.g. a Polish poetry collection filed under James Patterson). Nothing is being
            // re-parented then, and adding the credited author only produced an author nothing points
            // at - carrying the local author's metadata id, too. Every refresh re-added one of these, so
            // a library accumulated hundreds of empty authors.
            if (remote.AuthorMetadata.Value.Id > 0 && remote.AuthorMetadata.Value.Id == local.AuthorMetadataId)
            {
                _logger.Debug($"Book {local} is credited to {remote.AuthorMetadata.Value.Name} upstream but stays with its current author; not adding a new author");
                return;
            }

            // TODO filter by metadata id before hitting database
            _logger.Trace($"Ensuring parent author exists [{remote.AuthorMetadata.Value.ForeignAuthorId}]");

            var newAuthor = _authorService.FindById(remote.AuthorMetadata.Value.ForeignAuthorId)
                ?? _authorService.FindByName(remote.AuthorMetadata.Value.Name);

            if (newAuthor == null)
            {
                var oldAuthor = local.Author.Value;
                var addAuthor = new Author
                {
                    Metadata = remote.AuthorMetadata.Value,
                    MetadataProfileId = oldAuthor.MetadataProfileId,
                    QualityProfileId = oldAuthor.QualityProfileId,
                    RootFolderPath = _rootFolderService.GetBestRootFolderPath(oldAuthor.Path),
                    Monitored = oldAuthor.Monitored,
                    Tags = oldAuthor.Tags
                };
                _logger.Debug($"Adding missing parent author {addAuthor}");
                _addAuthorService.AddAuthor(addAuthor);
            }
        }

        protected override bool ShouldDelete(Book local)
        {
            // not manually added and has no files
            return local.AddOptions.AddType != BookAddType.Manual &&
                !_mediaFileService.GetFilesByBook(local.Id).Any();
        }

        protected override void LogProgress(Book local)
        {
            _logger.ProgressInfo("Updating Info for {0}", local.Title);
        }

        protected override bool IsMerge(Book local, Book remote)
        {
            return local.ForeignBookId != remote.ForeignBookId;
        }

        protected override UpdateResult UpdateEntity(Book local, Book remote)
        {
            UpdateResult result;

            remote.UseDbFieldsFrom(local);
            remote.FillBlanksFrom(local);

            if (local.Title != (remote.Title ?? "Unknown") ||
                local.ForeignBookId != remote.ForeignBookId ||
                local.AuthorMetadata.Value.ForeignAuthorId != remote.AuthorMetadata.Value.ForeignAuthorId)
            {
                result = UpdateResult.UpdateTags;
            }
            else if (!local.Equals(remote))
            {
                result = UpdateResult.Standard;
            }
            else
            {
                result = UpdateResult.None;
            }

            // Force update and fetch covers if images have changed so that we can write them into tags
            // if (remote.Images.Any() && !local.Images.SequenceEqual(remote.Images))
            // {
            //     _mediaCoverService.EnsureBookCovers(remote);
            //     result = UpdateResult.UpdateTags;
            // }
            local.UseMetadataFrom(remote);

            local.AuthorMetadataId = remote.AuthorMetadata.Value.Id;
            local.LastInfoSync = DateTime.UtcNow;

            return result;
        }

        protected override UpdateResult MergeEntity(Book local, Book target, Book remote)
        {
            _logger.Warn($"Book {local} was merged with {remote} because the original was a duplicate.");

            // Resolve the edition before touching anything: an EditionId of 0 would orphan the files, so a target
            // with no editions at all must fail the merge rather than be written back.
            var targetEdition = target.Editions.Value.GetMonitoredEdition() ?? throw new InvalidOperationException($"Book {target} has no editions to merge files into");

            // Update book ids for trackfiles
            var files = _mediaFileService.GetFilesByBook(local.Id);
            files.ForEach(x => x.EditionId = targetEdition.Id);
            _mediaFileService.Update(files);

            // Update book ids for history
            var items = _historyService.GetByBook(local.Id, null);
            items.ForEach(x => x.BookId = target.Id);
            _historyService.UpdateMany(items);

            // Finally delete the old book
            _bookService.DeleteMany(new List<Book> { local });

            return UpdateResult.UpdateTags;
        }

        protected override Book GetEntityByForeignId(Book local)
        {
            return _bookService.FindById(local.ForeignBookId);
        }

        protected override void SaveEntity(Book local)
        {
            // Use UpdateMany to avoid firing the book edited event
            _bookService.UpdateMany(new List<Book> { local });
        }

        protected override void DeleteEntity(Book local, bool deleteFiles)
        {
            _bookService.DeleteBook(local.Id, deleteFiles);
        }

        protected override List<Edition> GetRemoteChildren(Book local, Book remote)
        {
            return remote.Editions.Value.DistinctBy(m => m.ForeignEditionId).ToList();
        }

        // An edition that holds a file is never deleted just because the remote list omits it. A language
        // filter can leave a book with no remote editions at all (a book stored under a foreign title whose
        // English edition carries your file), and deleting the edition would leave the file dangling.
        protected override bool IsChildPinned(Edition local)
        {
            if (local.Id == 0 || !_mediaFileService.GetFilesByEdition(local.Id).Any())
            {
                return false;
            }

            _logger.Warn("Keeping edition {0}: it has files but the metadata source did not report it", local);
            return true;
        }

        protected override List<Edition> GetLocalChildren(Book entity, List<Edition> remoteChildren)
        {
            return _editionService.GetEditionsForRefresh(entity.Id, remoteChildren.Select(x => x.ForeignEditionId).ToList());
        }

        protected override Tuple<Edition, List<Edition>> GetMatchingExistingChildren(List<Edition> existingChildren, Edition remote, List<Edition> remoteChildren)
        {
            var existingChild = existingChildren.SingleOrDefault(x => x.ForeignEditionId == remote.ForeignEditionId);

            // Unlike books/authors (see RefreshBookService.GetRemoteData / RefreshAuthorService's
            // own matching), an edition has no title to fall back on when its id changes out from
            // under it after a Metadata Source switch - most editions of a book share the book's
            // own title, so there's nothing distinctive to match by. What IS reliable: a BookFile
            // is linked only by EditionId (see BookFile.cs - there's no BookId), so if the edition
            // backing it gets deleted here rather than re-matched, the file is left with a
            // dangling id that GetFilesByBook can no longer resolve through - and since
            // RefreshBookService.ShouldDelete checks exactly that join, the book itself then looks
            // fileless and becomes eligible for deletion too, on the very next refresh.
            //
            // Only handle the single-local-edition case: with exactly one local edition, whichever
            // remote edition needs a match is unambiguously it, so re-target it in place instead
            // of deleting it and inserting the remote one file-less. With more than one local
            // edition there's no reliable way to know which should absorb which remote edition, so
            // leave those to the existing add/delete behavior rather than risk re-targeting the
            // wrong file onto the wrong edition. Require it to actually matter too (monitored, or
            // carrying a file) - an unmonitored, fileless extra edition re-targeting itself isn't
            // worth the risk for no benefit.
            if (existingChild == null && existingChildren.Count == 1)
            {
                var candidate = existingChildren[0];

                // Only when the local edition's own id has actually disappeared from the remote list,
                // which is the source-switch case this is for. If the remote list still carries it, it
                // will match by id on its own turn; claiming it here for some other remote edition would
                // relabel it (seen live: a file-bearing Ukrainian edition relabelled as the English
                // Kindle edition) and then queue its real id for insert as new, which the unique index
                // on ForeignEditionId rejects - so the refresh failed and English editions never arrived.
                var candidateStillRemote = remoteChildren != null &&
                                           remoteChildren.Any(x => x.ForeignEditionId == candidate.ForeignEditionId);

                if (!candidateStillRemote &&
                    (candidate.Monitored || _mediaFileService.GetFilesByEdition(candidate.Id).Any()))
                {
                    existingChild = candidate;

                    // Claim it now so a book with more than one remote edition can't also match
                    // this same local edition again on a later iteration of this loop (existingChildren
                    // is the same list instance across every call for this book's SortChildren pass).
                    existingChildren.Remove(candidate);
                }
            }

            return Tuple.Create(existingChild, new List<Edition>());
        }

        protected override void PrepareNewChild(Edition child, Book entity)
        {
            child.BookId = entity.Id;
            child.Book = entity;
        }

        protected override void PrepareExistingChild(Edition local, Edition remote, Book entity)
        {
            local.BookId = entity.Id;
            local.Book = entity;

            if (local.ForeignEditionId == remote.ForeignEditionId)
            {
                remote.FillBlanksFrom(local);
            }

            // Normally already true - that's how the plain id match in GetMatchingExistingChildren
            // found `local` in the first place. But its fallback for a Metadata-Source-switched
            // book matches by which edition holds a file/is monitored, not by id, so `local` can
            // still carry its old, stale ForeignEditionId here. RefreshEditionService.RefreshEditionInfo
            // re-derives the local/remote pairing for its "update" list by looking up
            // remoteEditions.Single(e => e.ForeignEditionId == edition.ForeignEditionId) against
            // the LOCAL edition's id before applying UseMetadataFrom - so if this weren't synced
            // now, that lookup would find nothing (the old id, by construction, matches no remote
            // edition) and throw.
            local.ForeignEditionId = remote.ForeignEditionId;

            remote.UseDbFieldsFrom(local);
        }

        protected override void AddChildren(List<Edition> children)
        {
            // hack - add the chilren in refresh children so we can control monitored status
        }

        private void MonitorSingleEdition(SortedChildren children)
        {
            children.Old.ForEach(x => x.Monitored = false);
            var monitored = children.Future.Where(x => x.Monitored).ToList();

            if (monitored.Count == 1)
            {
                return;
            }

            if (monitored.Count == 0)
            {
                monitored = children.Future;
            }

            if (monitored.Count == 0)
            {
                // there are no future children so nothing to do
                return;
            }

            var toMonitor = monitored.OrderByDescending(x => x.Id > 0 ? _mediaFileService.GetFilesByEdition(x.Id).Count : 0)
                .ThenByDescending(x => x.Ratings.Popularity).First();

            monitored.ForEach(x => x.Monitored = false);
            toMonitor.Monitored = true;

            // force update of anything we've messed with
            var extraToUpdate = children.UpToDate.Where(x => monitored.Contains(x));
            children.UpToDate = children.UpToDate.Except(extraToUpdate).ToList();
            children.Updated.AddRange(extraToUpdate);

            Debug.Assert(!children.Future.Any() || children.Future.Count(x => x.Monitored) == 1, "one edition monitored");
        }

        protected override bool RefreshChildren(SortedChildren localChildren, List<Edition> remoteChildren, Author remoteData, bool forceChildRefresh, bool forceUpdateFileTags, DateTime? lastUpdate)
        {
            // make sure only one of the releases ends up monitored
            MonitorSingleEdition(localChildren);

            localChildren.All.ForEach(x => _logger.Trace($"release: {x} monitored: {x.Monitored}"));

            _editionService.InsertMany(localChildren.Added);

            return _refreshEditionService.RefreshEditionInfo(localChildren.Added, localChildren.Updated, localChildren.Merged, localChildren.Deleted, localChildren.UpToDate, remoteChildren, forceUpdateFileTags);
        }

        protected override void PublishEntityUpdatedEvent(Book entity)
        {
            // Fetch fresh from DB so all lazy loads are available
            _eventAggregator.PublishEvent(new BookUpdatedEvent(_bookService.GetBook(entity.Id)));
        }

        public bool RefreshBookInfo(List<Book> books, List<Book> remoteBooks, Author remoteData, bool forceBookRefresh, bool forceUpdateFileTags, DateTime? lastUpdate)
        {
            var updated = false;

            foreach (var book in books)
            {
                if (forceBookRefresh || _checkIfBookShouldBeRefreshed.ShouldRefresh(book))
                {
                    updated |= RefreshBookInfo(book, remoteBooks, remoteData, forceUpdateFileTags);
                }
                else
                {
                    _logger.Debug("Skipping refresh of book: {0}", book.Title);
                }
            }

            return updated;
        }

        public bool RefreshBookInfo(Book book, List<Book> remoteBooks, Author remoteData, bool forceUpdateFileTags)
        {
            return RefreshEntityInfo(book, remoteBooks, remoteData, true, forceUpdateFileTags, null);
        }

        public bool RefreshBookInfo(Book book)
        {
            var data = GetSkyhookData(book);

            // The provider no longer knows this book (GetSkyhookData already logged it). Nothing to
            // refresh from, so leave the local record alone instead of crashing.
            if (data == null)
            {
                return false;
            }

            return RefreshBookInfo(book, data.Books, data, false);
        }

        public void Execute(BulkRefreshBookCommand message)
        {
            var books = _bookService.GetBooks(message.BookIds);

            foreach (var book in books)
            {
                RefreshBookInfo(book);
            }
        }

        public void Execute(RefreshBookCommand message)
        {
            if (message.BookId.HasValue)
            {
                var book = _bookService.GetBook(message.BookId.Value);

                try
                {
                    RefreshBookInfo(book);
                }
                finally
                {
                    // Also when the usual source can't be asked: the others may still know what is missing.
                    _fillMissingBookInfo.Fill(book.Id);
                }
            }
        }
    }
}
