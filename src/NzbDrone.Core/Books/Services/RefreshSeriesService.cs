using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;

namespace NzbDrone.Core.Books
{
    public interface IRefreshSeriesService
    {
        bool RefreshSeriesInfo(int authorMetadataId, List<Series> remoteBooks, Author remoteData, bool forceBookRefresh, bool forceUpdateFileTags, DateTime? lastUpdate);
    }

    public class RefreshSeriesService : RefreshEntityServiceBase<Series, SeriesBookLink>, IRefreshSeriesService
    {
        private readonly IBookService _bookService;
        private readonly ISeriesService _seriesService;
        private readonly ISeriesBookLinkService _linkService;
        private readonly IRefreshSeriesBookLinkService _refreshLinkService;
        private readonly Logger _logger;

        public RefreshSeriesService(IBookService bookService,
                                    ISeriesService seriesService,
                                    ISeriesBookLinkService linkService,
                                    IRefreshSeriesBookLinkService refreshLinkService,
                                    IAuthorMetadataService authorMetadataService,
                                    Logger logger)
        : base(logger, authorMetadataService)
        {
            _bookService = bookService;
            _seriesService = seriesService;
            _linkService = linkService;
            _refreshLinkService = refreshLinkService;
            _logger = logger;
        }

        protected override RemoteData GetRemoteData(Series local, List<Series> remote, Author data)
        {
            return new RemoteData
            {
                Entity = remote.SingleOrDefault(x => x.ForeignSeriesId == local.ForeignSeriesId)
            };
        }

        protected override bool IsMerge(Series local, Series remote)
        {
            return local.ForeignSeriesId != remote.ForeignSeriesId;
        }

        protected override UpdateResult UpdateEntity(Series local, Series remote)
        {
            if (local.Equals(remote))
            {
                return UpdateResult.None;
            }

            local.UseMetadataFrom(remote);

            return UpdateResult.UpdateTags;
        }

        protected override Series GetEntityByForeignId(Series local)
        {
            return _seriesService.FindById(local.ForeignSeriesId);
        }

        protected override void SaveEntity(Series local)
        {
            // Use UpdateMany to avoid firing the book edited event
            _seriesService.UpdateMany(new List<Series> { local });
        }

        protected override void DeleteEntity(Series local, bool deleteFiles)
        {
            _logger.Trace($"Removing links for series {local} author {local.ForeignAuthorId}");
            var children = GetLocalChildren(local, null);

            // A pinned link is a manual fix that must survive refreshes, even when the metadata source no
            // longer reports the whole series. Only unpinned links go, and the series stays while any remain.
            _linkService.DeleteMany(children.Where(x => !x.Pinned).ToList());

            if (!_linkService.GetLinksBySeries(local.Id).Any())
            {
                _logger.Trace($"Series {local} has no links remaining, removing");
                _seriesService.Delete(local.Id);
            }
        }

        protected override List<SeriesBookLink> GetRemoteChildren(Series local, Series remote)
        {
            return remote.LinkItems;
        }

        protected override List<SeriesBookLink> GetLocalChildren(Series entity, List<SeriesBookLink> remoteChildren)
        {
            return _linkService.GetLinksBySeriesAndAuthor(entity.Id, entity.ForeignAuthorId);
        }

        protected override bool IsChildPinned(SeriesBookLink local)
        {
            return local.Pinned;
        }

        protected override Tuple<SeriesBookLink, List<SeriesBookLink>> GetMatchingExistingChildren(List<SeriesBookLink> existingChildren, SeriesBookLink remote, List<SeriesBookLink> remoteChildren)
        {
            var existingChild = existingChildren.SingleOrDefault(x => x.BookId == remote.Book.Value.Id);
            var mergeChildren = new List<SeriesBookLink>();
            return Tuple.Create(existingChild, mergeChildren);
        }

        protected override void PrepareNewChild(SeriesBookLink child, Series entity)
        {
            child.Series = entity;
            child.SeriesId = entity.Id;
            child.BookId = child.Book.Value.Id;
        }

        protected override void PrepareExistingChild(SeriesBookLink local, SeriesBookLink remote, Series entity)
        {
            local.Series = entity;
            local.SeriesId = entity.Id;

            remote.Id = local.Id;
            remote.BookId = local.BookId;
            remote.SeriesId = entity.Id;
        }

        protected override void AddChildren(List<SeriesBookLink> children)
        {
            _linkService.InsertMany(children);
        }

        protected override bool RefreshChildren(SortedChildren localChildren, List<SeriesBookLink> remoteChildren, Author remoteData, bool forceChildRefresh, bool forceUpdateFileTags, DateTime? lastUpdate)
        {
            return _refreshLinkService.RefreshSeriesBookLinkInfo(localChildren.Added, localChildren.Updated, localChildren.Merged, localChildren.Deleted, localChildren.UpToDate, remoteChildren, forceUpdateFileTags);
        }

        // Goodreads' own feed only names a series in the title of some editions, so one it doesn't mention is unknown
        // rather than gone. Leave those series out of the refresh, and add the books it leaves out of the others.
        private List<Series> KeepUnlisted(List<Series> existing, List<Series> remoteSeries, List<Book> books, string foreignAuthorId)
        {
            var listed = new List<Series>();

            foreach (var series in existing)
            {
                var remote = remoteSeries.FirstOrDefault(x => x.ForeignSeriesId == series.ForeignSeriesId);

                if (remote == null)
                {
                    // The same series under another id does replace it, or its books would be in it twice.
                    if (remoteSeries.Any(x => x.Title == series.Title))
                    {
                        listed.Add(series);
                    }

                    continue;
                }

                var listedBookIds = remote.LinkItems.Value.Select(x => x.Book.Value.ForeignBookId).ToHashSet();

                foreach (var link in _linkService.GetLinksBySeriesAndAuthor(series.Id, foreignAuthorId))
                {
                    var book = books.FirstOrDefault(x => x.Id == link.BookId);

                    if (book != null && !listedBookIds.Contains(book.ForeignBookId))
                    {
                        link.Book = book;
                        remote.LinkItems.Value.Add(link);
                    }
                }

                listed.Add(series);
            }

            return listed;
        }

        public bool RefreshSeriesInfo(int authorMetadataId, List<Series> remoteSeries, Author remoteData, bool forceBookRefresh, bool forceUpdateFileTags, DateTime? lastUpdate)
        {
            var updated = false;

            var existingByAuthor = _seriesService.GetByAuthorMetadataId(authorMetadataId);

            // The metadata source can return a "successful" response with no series at all when its own
            // downstream series lookup silently fails, which looks identical to an author genuinely having
            // no series anymore. Treat "had series before, now none at all" as a likely source hiccup and
            // skip the refresh rather than deleting every series link for the author.
            if (existingByAuthor.Any() && (remoteSeries == null || !remoteSeries.Any()))
            {
                _logger.Warn("Metadata source returned no series for author {0} despite {1} existing locally; skipping series refresh to avoid deleting them", authorMetadataId, existingByAuthor.Count);
                return false;
            }

            var existingBySeries = _seriesService.FindById(remoteSeries.Select(x => x.ForeignSeriesId).ToList());
            var existing = existingByAuthor.Concat(existingBySeries).GroupBy(x => x.ForeignSeriesId).Select(x => x.First()).ToList();

            var books = _bookService.GetBooksByAuthorMetadataId(authorMetadataId);
            var bookDict = books.ToDictionary(x => x.ForeignBookId);
            var links = new List<SeriesBookLink>();

            foreach (var s in remoteData.Series.Value)
            {
                s?.LinkItems?.Value.ForEach(x => x.Series = s);
                var booksToAdd = s?.LinkItems?.Value
                    .Where(x => bookDict.ContainsKey(x.Book.Value.ForeignBookId)) ?? new List<SeriesBookLink>();
                links.AddRange(booksToAdd);
            }

            var grouped = links.GroupBy(x => x.Series.Value);

            // Put in the links that go with the books we actually have
            foreach (var group in grouped)
            {
                group.Key.LinkItems = group.ToList();
            }

            remoteSeries = grouped.Select(x => x.Key).ToList();

            if ("goodreads".Equals(remoteData.Metadata?.Value?.MetadataSource, StringComparison.OrdinalIgnoreCase))
            {
                existing = KeepUnlisted(existing, remoteSeries, books, remoteData.ForeignAuthorId);
            }

            var toAdd = remoteSeries.ExceptBy(x => x.ForeignSeriesId, existing, x => x.ForeignSeriesId, StringComparer.Ordinal).ToList();
            var all = toAdd.Union(existing).ToList();

            _seriesService.InsertMany(toAdd);

            foreach (var item in all)
            {
                item.ForeignAuthorId = remoteData.ForeignAuthorId;
                updated |= RefreshEntityInfo(item, remoteSeries, remoteData, true, forceUpdateFileTags, null);
            }

            return updated;
        }
    }
}
