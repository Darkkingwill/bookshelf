using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Books;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.BookImport;
using NzbDrone.Core.MediaFiles.BookImport.Manual;
using NzbDrone.Core.MediaFiles.BookImport.Specifications;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.BookImport
{
    [TestFixture]
    public class ManualImportServiceFixture : CoreTest<ManualImportService>
    {
        private readonly string _copyPath = "/downloads/copy.m4b".AsOsAgnostic();

        private Author _author;
        private Book _book;
        private Edition _edition;
        private List<BookFile> _library;
        private List<ImportDecision<LocalBook>> _imported;

        [SetUp]
        public void Setup()
        {
            _author = new Author { Id = 2, Path = "/library/author".AsOsAgnostic(), Metadata = new AuthorMetadata() };
            _edition = new Edition { Id = 3, BookId = 7, ForeignEditionId = "3", Title = "Book" };
            _book = new Book { Id = 7, Title = "Book", Author = _author };
            _imported = new List<ImportDecision<LocalBook>>();
            _library = new List<BookFile>
            {
                new BookFile { Id = 1, Path = "/library/author/Book/Book.m4b".AsOsAgnostic(), Narrator = "Jane Doe", Edition = _edition },
                new BookFile { Id = 2, Path = "/library/author/Book {Ann Lee}/Book.m4b".AsOsAgnostic(), Narrator = "Ann Lee", Recording = "Ann Lee", Edition = _edition }
            };

            Mocker.GetMock<IMediaFileService>().Setup(x => x.GetFilesByBook(7)).Returns(() => _library);
            Mocker.GetMock<IAuthorService>().Setup(x => x.GetAuthor(2)).Returns(_author);
            Mocker.GetMock<IBookService>().Setup(x => x.GetBook(7)).Returns(_book);
            Mocker.GetMock<IEditionService>().Setup(x => x.GetEditionByForeignEditionId("3")).Returns(_edition);
            Mocker.GetMock<IRootFolderService>().Setup(x => x.GetBestRootFolder(_author.Path)).Returns(new RootFolder());
            Mocker.GetMock<IDiskProvider>().Setup(x => x.GetFileInfo(It.IsAny<string>())).Returns(Mock.Of<IFileInfo>());
            Mocker.GetMock<IDiskProvider>().Setup(x => x.FileExists(_copyPath)).Returns(true);
            Mocker.GetMock<IMetadataTagService>().Setup(x => x.ReadTags(It.IsAny<IFileInfo>())).Returns(new ParsedTrackInfo());
            Mocker.GetMock<IBookRecordingService>().Setup(x => x.FindNarrator(It.IsAny<string>(), It.IsAny<IEnumerable<string>>())).Returns("Bob Ray");

            Mocker.GetMock<IImportApprovedBooks>()
                .Setup(x => x.Import(It.IsAny<List<ImportDecision<LocalBook>>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                .Callback<List<ImportDecision<LocalBook>>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => _imported.AddRange(d))
                .Returns<List<ImportDecision<LocalBook>>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => d.Select(x => new ImportResult(x, x.Rejections.Select(r => r.Reason).ToArray())).ToList());

            Mocker.GetMock<INamingConfigService>().Setup(x => x.GetConfig()).Returns(new NamingConfig { RenameBooks = true });
        }

        private ManualImportFile GivenFile(RecordingImportMode mode, string recording, string path = null)
        {
            return new ManualImportFile
            {
                Path = path ?? _copyPath,
                AuthorId = 2,
                BookId = 7,
                ForeignEditionId = "3",
                Quality = new QualityModel(Quality.M4B),
                RecordingMode = mode,
                Recording = recording
            };
        }

        private ImportDecision<LocalBook> WhenImporting(RecordingImportMode mode, string recording, string path = null)
        {
            Subject.Execute(new ManualImportCommand { Files = new List<ManualImportFile> { GivenFile(mode, recording, path) } });

            return _imported.Single();
        }

        [TestCase(null, null)]
        [TestCase("", null)]
        [TestCase("Ann Lee", "Ann Lee")]
        public void should_replace_the_recording_that_was_picked(string recording, string expected)
        {
            var decision = WhenImporting(RecordingImportMode.Replace, recording);

            decision.Rejections.Should().BeEmpty();
            decision.Item.Recording.Should().Be(expected);
            decision.Item.ReplaceRecording.Should().BeTrue();
            decision.Item.Narrator.Should().Be("Bob Ray");
        }

        [Test]
        public void should_not_replace_a_recording_that_is_gone()
        {
            WhenImporting(RecordingImportMode.Replace, "Somebody Else").Rejections.Should().HaveCount(1);

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_keep_both_recordings()
        {
            var decision = WhenImporting(RecordingImportMode.KeepBoth, "Bob Ray");

            decision.Rejections.Should().BeEmpty();
            decision.Item.Recording.Should().Be("Bob Ray");
            decision.Item.ReplaceRecording.Should().BeFalse();
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("ann lee")]
        public void should_not_keep_both_under_a_name_that_does_not_tell_them_apart(string recording)
        {
            WhenImporting(RecordingImportMode.KeepBoth, recording).Rejections.Should().HaveCount(1);

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_leave_a_library_file_the_recording_it_is()
        {
            var decision = WhenImporting(RecordingImportMode.Automatic, null, _library[1].Path);

            decision.Rejections.Should().BeEmpty();
            decision.Item.Recording.Should().Be("Ann Lee");
        }

        [TestCase(RecordingImportMode.KeepBoth, "Bob Ray", true, true)]
        [TestCase(RecordingImportMode.Replace, null, true, true)]
        [TestCase(RecordingImportMode.Automatic, null, true, false)]
        [TestCase(RecordingImportMode.KeepBoth, "Bob Ray", false, false)]
        [TestCase(RecordingImportMode.KeepBoth, "Ann Lee", true, false)]
        public void should_move_a_library_file_to_the_folder_of_the_chosen_recording(RecordingImportMode mode, string recording, bool isInLibrary, bool expected)
        {
            var path = "/library/author/unsorted/copy.m4b".AsOsAgnostic();

            if (isInLibrary)
            {
                Mocker.GetMock<IRootFolderService>().Setup(x => x.GetBestRootFolder(path)).Returns(new RootFolder());
            }

            Mocker.GetMock<IMediaFileService>().Setup(x => x.GetFileWithPath(path)).Returns(new BookFile { Id = 9 });

            WhenImporting(mode, recording, path);

            Mocker.GetMock<IManageCommandQueue>().Verify(
                x => x.Push(It.Is<RenameFilesCommand>(c => c.AuthorId == 2 && c.Files.Single() == 9), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()),
                expected ? Times.Once() : Times.Never());

            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_count_the_parts_of_every_recording_on_their_own()
        {
            Subject.Execute(new ManualImportCommand
            {
                Files = new List<ManualImportFile>
                {
                    GivenFile(RecordingImportMode.KeepBoth, "Bob Ray", "/downloads/1.mp3".AsOsAgnostic()),
                    GivenFile(RecordingImportMode.KeepBoth, "Bob Ray", "/downloads/2.mp3".AsOsAgnostic()),
                    GivenFile(RecordingImportMode.Replace, string.Empty, "/downloads/3.m4b".AsOsAgnostic())
                }
            });

            _imported.Select(x => x.Item.PartCount).Should().Equal(2, 2, 1);
        }

        private ManualImportItem GivenItem(RecordingMatchType type, bool isCertain = false, RecordingInfo recording = null)
        {
            var localBook = new LocalBook
            {
                Path = _copyPath,
                Author = _author,
                Book = _book,
                Edition = _edition,
                Quality = new QualityModel(Quality.M4B),
                RecordingMatch = new RecordingMatch
                {
                    Type = type,
                    IsCertain = isCertain,
                    Recording = recording,
                    Narrator = "Bob Ray",
                    Duration = 3600,
                    Existing = type == RecordingMatchType.NoFiles ? new List<RecordingInfo>() : new List<RecordingInfo> { new RecordingInfo(), new RecordingInfo { Name = "Ann Lee" } }
                }
            };

            var rejections = new[] { new Rejection("Something else"), new Rejection(DifferentRecordingSpecification.RejectionPrefix + ". This one: ...") };

            Mocker.GetMock<IMakeImportDecision>()
                .Setup(x => x.GetImportDecisions(It.IsAny<List<IFileInfo>>(), It.IsAny<IdentificationOverrides>(), It.IsAny<ImportDecisionMakerInfo>(), It.IsAny<ImportDecisionMakerConfig>()))
                .Returns(new List<ImportDecision<LocalBook>> { new ImportDecision<LocalBook>(localBook, rejections) });

            return Subject.GetMediaFiles(_copyPath, null, null, FilterFilesType.None, false).Single();
        }

        [TestCase(RecordingMatchType.Different)]
        [TestCase(RecordingMatchType.Unknown)]
        [TestCase(RecordingMatchType.Same)]
        public void should_ask_what_to_do_with_another_copy(RecordingMatchType type)
        {
            var item = GivenItem(type, false, new RecordingInfo());

            item.NeedsRecordingChoice.Should().BeTrue();
            item.RecordingMode.Should().Be(RecordingImportMode.Automatic);
            item.ExistingRecordings.Should().HaveCount(2);
            item.Narrator.Should().Be("Bob Ray");
            item.Duration.Should().Be(3600);
        }

        [Test]
        public void should_not_ask_when_it_is_certainly_the_same_recording()
        {
            var item = GivenItem(RecordingMatchType.Same, true, new RecordingInfo { Name = "Ann Lee" });

            item.NeedsRecordingChoice.Should().BeFalse();
            item.RecordingMode.Should().Be(RecordingImportMode.Replace);
            item.Recording.Should().Be("Ann Lee");
        }

        [Test]
        public void should_not_ask_for_the_first_copy_of_a_book()
        {
            var item = GivenItem(RecordingMatchType.NoFiles);

            item.NeedsRecordingChoice.Should().BeFalse();
            item.RecordingMode.Should().Be(RecordingImportMode.Automatic);
        }

        [Test]
        public void should_ask_instead_of_rejecting_another_recording()
        {
            GivenItem(RecordingMatchType.Different).Rejections.Select(x => x.Reason).Should().Equal("Something else");
        }

        [TestCase(RecordingImportMode.KeepBoth, "Bob Ray", true)]
        [TestCase(RecordingImportMode.Replace, "Ann Lee", true)]
        [TestCase(RecordingImportMode.Replace, "Somebody Else", false)]
        public void should_remember_a_choice_as_long_as_it_makes_sense(RecordingImportMode mode, string recording, bool isKept)
        {
            var item = GivenItem(RecordingMatchType.Different);

            item.RecordingMode = mode;
            item.Recording = recording;

            var updated = Subject.UpdateItems(new List<ManualImportItem> { item }).Single();

            updated.NeedsRecordingChoice.Should().Be(!isKept);
            updated.RecordingMode.Should().Be(isKept ? mode : RecordingImportMode.Automatic);
            updated.Recording.Should().Be(isKept ? recording : null);
        }
    }
}
