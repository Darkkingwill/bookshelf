using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Books;
using NzbDrone.Core.Download;
using NzbDrone.Core.History;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles
{
    [TestFixture]
    public class BookRecordingServiceFixture : CoreTest<BookRecordingService>
    {
        private const int Hour = 3600;

        private List<BookFile> _library;
        private Edition _edition;

        [SetUp]
        public void Setup()
        {
            _library = new List<BookFile>();
            _edition = new Edition { Id = 3, BookId = 7 };

            Mocker.GetMock<IMediaFileService>()
                .Setup(x => x.GetFilesByBook(7))
                .Returns(() => _library.ToList());

            Mocker.GetMock<IMediaFileService>()
                .Setup(x => x.GetFileWithPath(It.IsAny<string>()))
                .Returns<string>(path => _library.FirstOrDefault(x => x.Path == path));

            Mocker.GetMock<IHistoryService>()
                .Setup(x => x.FindByDownloadId(It.IsAny<string>()))
                .Returns(new List<EntityHistory>());

            Mocker.GetMock<IHistoryService>()
                .Setup(x => x.GetByBook(It.IsAny<int>(), It.IsAny<EntityHistoryEventType?>()))
                .Returns(new List<EntityHistory>());

            Mocker.GetMock<IDiskProvider>()
                .Setup(x => x.FileExists(It.IsAny<string>()))
                .Returns(true);

            Mocker.GetMock<IDiskProvider>()
                .Setup(x => x.GetFileInfo(It.IsAny<string>()))
                .Returns(Mock.Of<IFileInfo>());
        }

        private BookFile GivenLibraryFile(string recording, string narrator, int? duration, string path = null)
        {
            var file = new BookFile
            {
                Id = _library.Count + 1,
                Path = path ?? $"/library/{recording ?? "main"}/{_library.Count + 1}.m4b".AsOsAgnostic(),
                Recording = recording,
                Narrator = narrator,
                Size = 100,
                Quality = new QualityModel(Quality.M4B),
                Edition = _edition,
                MediaInfo = new MediaInfoModel { AudioDuration = duration }
            };

            _library.Add(file);

            return file;
        }

        private LocalEdition GivenCopy(string narrator, int duration, params string[] paths)
        {
            var books = (paths.Any() ? paths : new[] { "/downloads/copy.m4b".AsOsAgnostic() }).Select(x => new LocalBook
            {
                Path = x,
                FileTrackInfo = new ParsedTrackInfo { Narrator = narrator, Duration = TimeSpan.FromSeconds(duration) }
            }).ToList();

            return new LocalEdition(books) { Edition = _edition, NewDownload = true };
        }

        private void GivenGrab(string downloadId, string title)
        {
            Mocker.GetMock<IHistoryService>()
                .Setup(x => x.FindByDownloadId(downloadId))
                .Returns(new List<EntityHistory> { new EntityHistory { EventType = EntityHistoryEventType.Grabbed, SourceTitle = title } });
        }

        private RecordingMatch Assign(LocalEdition copy, DownloadClientItem item = null)
        {
            Subject.AssignRecording(copy, item);

            return copy.LocalBooks.First().RecordingMatch;
        }

        [Test]
        public void should_list_the_main_recording_first_and_add_up_its_parts()
        {
            GivenLibraryFile("Ann Lee", "Ann Lee", 9 * Hour);
            GivenLibraryFile(null, "Jane Doe", 5 * Hour);
            GivenLibraryFile(null, "Jane Doe", 6 * Hour);

            var recordings = Subject.GetRecordings(_library);

            recordings.Select(x => x.Name).Should().Equal(null, "Ann Lee");
            recordings.First().Narrator.Should().Be("Jane Doe");
            recordings.First().Duration.Should().Be(11 * Hour);
            recordings.First().Size.Should().Be(200);
            recordings.First().Files.Should().HaveCount(2);
        }

        [Test]
        public void should_not_give_a_length_when_one_part_is_unknown()
        {
            GivenLibraryFile(null, "Jane Doe", 5 * Hour);
            GivenLibraryFile(null, "Jane Doe", 0);

            Subject.GetRecordings(_library).Single().Duration.Should().Be(0);
        }

        [Test]
        public void should_read_a_file_nothing_is_known_about_and_remember_it()
        {
            var file = GivenLibraryFile(null, null, null);

            Mocker.GetMock<IMetadataTagService>()
                .Setup(x => x.ReadTags(It.IsAny<IFileInfo>()))
                .Returns(new ParsedTrackInfo { Narrator = "Read by Jane Doe", Duration = TimeSpan.FromHours(5) });

            Subject.FillMissingInfo(_library);

            file.Narrator.Should().Be("Jane Doe");
            file.MediaInfo.AudioDuration.Should().Be(5 * Hour);

            Mocker.GetMock<IMediaFileService>().Verify(x => x.UpdateRecordingInfo(It.Is<List<BookFile>>(f => f.Count == 1)), Times.Once());
        }

        [Test]
        public void should_only_read_a_file_once_even_when_it_says_nothing()
        {
            GivenLibraryFile(null, null, null);

            Mocker.GetMock<IMetadataTagService>()
                .Setup(x => x.ReadTags(It.IsAny<IFileInfo>()))
                .Returns(new ParsedTrackInfo());

            Subject.FillMissingInfo(_library);
            Subject.FillMissingInfo(_library);

            Mocker.GetMock<IMetadataTagService>().Verify(x => x.ReadTags(It.IsAny<IFileInfo>()), Times.Once());
        }

        [Test]
        public void should_not_fail_on_a_file_that_cannot_be_read()
        {
            GivenLibraryFile(null, null, null);

            Mocker.GetMock<IMetadataTagService>()
                .Setup(x => x.ReadTags(It.IsAny<IFileInfo>()))
                .Throws(new Exception("broken"));

            Subject.GetRecordings(_library).Should().HaveCount(1);

            Mocker.GetMock<IMediaFileService>().Verify(x => x.UpdateRecordingInfo(It.IsAny<List<BookFile>>()), Times.Never());
        }

        [Test]
        public void should_not_read_an_ebook()
        {
            GivenLibraryFile(null, null, null, "/library/book.epub".AsOsAgnostic());

            Subject.FillMissingInfo(_library);

            Mocker.GetMock<IMetadataTagService>().Verify(x => x.ReadTags(It.IsAny<IFileInfo>()), Times.Never());
        }

        [Test]
        public void should_have_nothing_to_compare_with_for_a_new_book()
        {
            Assign(GivenCopy("Jane Doe", 5 * Hour)).Type.Should().Be(RecordingMatchType.NoFiles);
        }

        [TestCase("Jane Doe", 5 * Hour, RecordingMatchType.Same, true)]
        [TestCase("Jane Doe", 0, RecordingMatchType.Same, false)]
        [TestCase(null, 5 * Hour, RecordingMatchType.Same, false)]
        [TestCase("Ann Lee", 5 * Hour, RecordingMatchType.Different, false)]
        [TestCase("Jane Doe", 9 * Hour, RecordingMatchType.Different, false)]
        [TestCase(null, 9 * Hour, RecordingMatchType.Different, false)]
        [TestCase(null, 0, RecordingMatchType.Unknown, false)]
        public void should_tell_whether_a_copy_is_the_same_recording(string narrator, int duration, RecordingMatchType expected, bool isCertain)
        {
            GivenLibraryFile(null, "Jane Doe", 5 * Hour);

            var match = Assign(GivenCopy(narrator, duration));

            match.Type.Should().Be(expected);
            match.IsCertain.Should().Be(isCertain);
        }

        [Test]
        public void should_take_a_copy_nothing_is_known_about_for_the_main_recording()
        {
            GivenLibraryFile(null, string.Empty, 0);

            var copy = GivenCopy(null, 0);

            Assign(copy).Type.Should().Be(RecordingMatchType.Unknown);
            copy.LocalBooks.Single().Recording.Should().BeNull();
        }

        [Test]
        public void should_find_the_additional_recording_a_copy_belongs_to()
        {
            GivenLibraryFile(null, "Jane Doe", 5 * Hour);
            GivenLibraryFile("Ann", "Ann Lee", 6 * Hour);

            var copy = GivenCopy("Ann Lee", 6 * Hour);

            Assign(copy).IsCertain.Should().BeTrue();
            copy.LocalBooks.Single().Recording.Should().Be("Ann");
        }

        [Test]
        public void should_add_up_the_parts_of_a_copy()
        {
            GivenLibraryFile(null, "Jane Doe", 10 * Hour);

            var copy = GivenCopy("Jane Doe", 5 * Hour, "/downloads/1.mp3".AsOsAgnostic(), "/downloads/2.mp3".AsOsAgnostic());

            Assign(copy).IsCertain.Should().BeTrue();
        }

        [Test]
        public void should_trust_the_release_that_was_grabbed_over_the_tags()
        {
            GivenLibraryFile(null, "Jane Doe", 5 * Hour);
            GivenGrab("abc", "Book by Author, narrated by Ann Lee [ENG / M4B]");

            var copy = GivenCopy("Jane Doe", 5 * Hour);

            Assign(copy, new DownloadClientItem { DownloadId = "abc" }).Type.Should().Be(RecordingMatchType.Different);
            copy.LocalBooks.Single().Narrator.Should().Be("Ann Lee");
        }

        [Test]
        public void should_leave_files_that_are_the_books_already_what_they_are()
        {
            GivenLibraryFile(null, "Jane Doe", 5 * Hour);
            var own = GivenLibraryFile("Ann", "Ann Lee", 6 * Hour);

            var copy = GivenCopy("Ann Lee", 6 * Hour, own.Path);

            Assign(copy).Should().BeNull();
            copy.LocalBooks.Single().Recording.Should().Be("Ann");
        }

        [Test]
        public void should_take_the_recording_from_the_folder_when_the_library_is_scanned()
        {
            var copy = GivenCopy(null, 0, "/library/Book {Ann Lee}/Book.m4b".AsOsAgnostic());
            copy.NewDownload = false;

            Assign(copy).Should().BeNull();
            copy.LocalBooks.Single().Recording.Should().Be("Ann Lee");
        }

        [Test]
        public void should_not_change_a_known_file_when_the_library_is_scanned()
        {
            var known = GivenLibraryFile(null, "Jane Doe", 5 * Hour, "/library/Book {Ann Lee}/Book.m4b".AsOsAgnostic());

            var copy = GivenCopy("Somebody Else", 5 * Hour, known.Path);
            copy.NewDownload = false;
            Subject.AssignRecording(copy, null);

            copy.LocalBooks.Single().Recording.Should().BeNull();
            copy.LocalBooks.Single().Narrator.Should().Be("Jane Doe");
        }
    }
}
