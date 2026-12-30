using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Download;
using NzbDrone.Core.History;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.MediaFiles
{
    public interface IBookRecordingService
    {
        List<RecordingInfo> GetRecordings(List<BookFile> bookFiles);
        void FillMissingInfo(List<BookFile> bookFiles);
        RecordingMatch FindMatch(string narrator, int duration, List<RecordingInfo> recordings);
        string FindNarrator(string downloadId, IEnumerable<string> narratorsInFiles);
        void AssignRecording(LocalEdition localEdition, DownloadClientItem downloadClientItem);
    }

    public class BookRecordingService : IBookRecordingService
    {
        private readonly IMediaFileService _mediaFileService;
        private readonly IMetadataTagService _metadataTagService;
        private readonly IHistoryService _historyService;
        private readonly IDiskProvider _diskProvider;
        private readonly Logger _logger;

        public BookRecordingService(IMediaFileService mediaFileService,
                                    IMetadataTagService metadataTagService,
                                    IHistoryService historyService,
                                    IDiskProvider diskProvider,
                                    Logger logger)
        {
            _mediaFileService = mediaFileService;
            _metadataTagService = metadataTagService;
            _historyService = historyService;
            _diskProvider = diskProvider;
            _logger = logger;
        }

        // The book's recordings, the main one first.
        public List<RecordingInfo> GetRecordings(List<BookFile> bookFiles)
        {
            FillMissingInfo(bookFiles);

            return bookFiles
                .GroupBy(x => BookRecording.CleanName(x.Recording) ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group =>
                {
                    var files = group.ToList();
                    var durations = files.Select(x => x.MediaInfo?.AudioDuration ?? 0).ToList();

                    return new RecordingInfo
                    {
                        Name = BookRecording.CleanName(files.First().Recording),
                        Narrator = files.Select(x => BookRecording.CleanNarrator(x.Narrator)).FirstOrDefault(x => x != null),
                        Duration = durations.All(x => x > 0) ? durations.Sum() : 0,
                        Size = files.Sum(x => x.Size),
                        Quality = files.First().Quality,
                        Files = files
                    };
                })
                .ToList();
        }

        // Files added before recordings were tracked have no narrator or length stored. They are read from the
        // file the first time somebody asks, and kept, so every file is only read once.
        public void FillMissingInfo(List<BookFile> bookFiles)
        {
            var updated = new List<BookFile>();

            foreach (var bookFile in bookFiles.Where(IsMissingInfo))
            {
                try
                {
                    if (!_diskProvider.FileExists(bookFile.Path))
                    {
                        continue;
                    }

                    var tags = _metadataTagService.ReadTags(_diskProvider.GetFileInfo(bookFile.Path));

                    if (bookFile.Narrator == null)
                    {
                        bookFile.Narrator = BookRecording.CleanNarrator(tags?.Narrator) ?? FindNarratorInHistory(bookFile) ?? string.Empty;
                    }

                    bookFile.MediaInfo = tags?.MediaInfo ?? bookFile.MediaInfo ?? new MediaInfoModel();
                    bookFile.MediaInfo.AudioDuration = (int)(tags?.Duration.TotalSeconds ?? 0);

                    updated.Add(bookFile);
                }
                catch (Exception ex)
                {
                    // Knowing the narrator is an extra; an unreadable file must not break whoever asked.
                    _logger.Debug(ex, "Could not read the narrator and length of {0}", bookFile.Path);
                }
            }

            if (updated.Any())
            {
                _mediaFileService.UpdateRecordingInfo(updated);
            }
        }

        public RecordingMatch FindMatch(string narrator, int duration, List<RecordingInfo> recordings)
        {
            var match = new RecordingMatch
            {
                Type = RecordingMatchType.NoFiles,
                Narrator = BookRecording.CleanNarrator(narrator),
                Duration = duration,
                Existing = recordings
            };

            if (!recordings.Any())
            {
                return match;
            }

            var compared = recordings
                .Select(x => new
                {
                    Recording = x,
                    SameNarrator = BookRecording.IsSameNarrator(x.Narrator, match.Narrator),
                    SameLength = BookRecording.IsSameLength(x.Duration, duration)
                })
                .ToList();

            var same = compared.FirstOrDefault(x => x.SameNarrator == true && x.SameLength == true) ??
                       compared.FirstOrDefault(x => x.SameNarrator != false && x.SameLength != false && (x.SameNarrator == true || x.SameLength == true));

            if (same != null)
            {
                match.Type = RecordingMatchType.Same;
                match.Recording = same.Recording;
                match.IsCertain = same.SameNarrator == true && same.SameLength == true;

                return match;
            }

            // Only the main recording takes a copy that cannot be told apart, the way it always has.
            var main = compared.FirstOrDefault(x => x.Recording.Name == null && x.SameNarrator == null && x.SameLength == null);

            match.Type = main == null ? RecordingMatchType.Different : RecordingMatchType.Unknown;
            match.Recording = main?.Recording;

            return match;
        }

        // The release that was grabbed names the narrator more reliably than the tags in its files do.
        public string FindNarrator(string downloadId, IEnumerable<string> narratorsInFiles)
        {
            return FindNarratorInGrab(downloadId) ??
                   narratorsInFiles
                       .Select(BookRecording.CleanNarrator)
                       .Where(x => x != null)
                       .GroupBy(x => x)
                       .OrderByDescending(x => x.Count())
                       .Select(x => x.Key)
                       .FirstOrDefault();
        }

        public void AssignRecording(LocalEdition localEdition, DownloadClientItem downloadClientItem)
        {
            var localBooks = localEdition.LocalBooks.Where(x => !x.AdditionalFile).ToList();

            if (!localBooks.Any())
            {
                return;
            }

            var narrator = FindNarrator(downloadClientItem?.DownloadId, localBooks.Select(x => x.FileTrackInfo?.Narrator)) ??
                           BookRecording.CleanNarrator(AudiobookTagText.ParseNarrator(downloadClientItem?.Title));

            foreach (var localBook in localBooks)
            {
                localBook.Narrator = narrator ?? string.Empty;
            }

            if (!localEdition.NewDownload)
            {
                // A file that is already in the library is what it was, or else what its folder says.
                foreach (var localBook in localBooks)
                {
                    var known = _mediaFileService.GetFileWithPath(localBook.Path);

                    localBook.Recording = known == null ? BookRecording.NameFromFolder(localBook.Path) : BookRecording.CleanName(known.Recording);
                    localBook.Narrator = known?.Narrator.IsNotNullOrWhiteSpace() == true ? known.Narrator : localBook.Narrator;
                }

                return;
            }

            var bookId = localEdition.Edition?.BookId ?? 0;
            var existing = bookId > 0 ? _mediaFileService.GetFilesByBook(bookId) : new List<BookFile>();
            var offeredAgain = existing.FirstOrDefault(x => localBooks.Any(l => l.Path.PathEquals(x.Path)));

            // Files that are this book's already are not another copy of it, and what lies next to them belongs to them.
            if (offeredAgain != null)
            {
                foreach (var localBook in localBooks)
                {
                    localBook.Recording = BookRecording.CleanName(offeredAgain.Recording);
                }

                return;
            }

            var match = FindMatch(narrator, TotalDuration(localBooks), GetRecordings(existing));

            foreach (var localBook in localBooks)
            {
                localBook.RecordingMatch = match;
                localBook.Recording = match.Recording?.Name;
            }
        }

        private static int TotalDuration(List<LocalBook> localBooks)
        {
            var durations = localBooks.Select(x => (int)(x.FileTrackInfo?.Duration.TotalSeconds ?? 0)).ToList();

            return durations.All(x => x > 0) ? durations.Sum() : 0;
        }

        private static bool IsMissingInfo(BookFile bookFile)
        {
            return (bookFile.Narrator == null || bookFile.MediaInfo?.AudioDuration == null) &&
                   bookFile.Path.IsNotNullOrWhiteSpace() &&
                   MediaFileExtensions.AudioExtensions.Contains(Path.GetExtension(bookFile.Path));
        }

        private string FindNarratorInGrab(string downloadId)
        {
            if (downloadId.IsNullOrWhiteSpace())
            {
                return null;
            }

            var grabs = _historyService.FindByDownloadId(downloadId)?.Where(x => x.EventType == EntityHistoryEventType.Grabbed);

            return BookRecording.CleanNarrator(AudiobookTagText.NarratorFromGrabs(grabs));
        }

        // The grab this very file came from, not the latest one, which may never have been imported.
        private string FindNarratorInHistory(BookFile bookFile)
        {
            var bookId = bookFile.Edition?.Value?.BookId ?? 0;

            if (bookId == 0)
            {
                return null;
            }

            var import = _historyService.GetByBook(bookId, EntityHistoryEventType.BookFileImported)?
                .OrderByDescending(x => x.Date)
                .FirstOrDefault(x => x.Data.Any(d => d.Key.Equals("importedPath", StringComparison.OrdinalIgnoreCase) && bookFile.Path.Equals(d.Value, StringComparison.Ordinal)));

            return FindNarratorInGrab(import?.DownloadId);
        }
    }
}
