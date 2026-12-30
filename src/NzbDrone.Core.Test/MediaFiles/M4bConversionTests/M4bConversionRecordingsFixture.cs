using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Commands;
using NzbDrone.Core.History;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.M4bConversion;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.M4bConversionTests
{
    [TestFixture]
    public class M4bConversionRecordingsFixture : CoreTest<M4bConversionService>
    {
        private List<BookFile> _library;
        private List<BookFile> _added;
        private List<List<string>> _converted;
        private List<M4bTags> _tags;

        [SetUp]
        public void Setup()
        {
            _library = new List<BookFile>();
            _added = new List<BookFile>();
            _converted = new List<List<string>>();
            _tags = new List<M4bTags>();

            var author = new Author { Id = 2, Path = "/library/author".AsOsAgnostic(), Metadata = new AuthorMetadata { Name = "Author" } };
            var edition = new Edition { Id = 3, BookId = 7, Title = "Book" };
            var otherEdition = new Edition { Id = 4, BookId = 7, Title = "Book (Full Cast)" };

            Mocker.GetMock<IBookService>().Setup(x => x.GetBook(7)).Returns(new Book { Id = 7, AuthorId = 2, Title = "Book" });
            Mocker.GetMock<IAuthorService>().Setup(x => x.GetAuthor(2)).Returns(author);
            Mocker.GetMock<IEditionService>().Setup(x => x.GetEdition(3)).Returns(edition);
            Mocker.GetMock<IEditionService>().Setup(x => x.GetEdition(4)).Returns(otherEdition);
            Mocker.GetMock<IMediaFileService>().Setup(x => x.GetFilesByBook(7)).Returns(() => _library.ToList());
            Mocker.GetMock<IMediaFileService>().Setup(x => x.Add(It.IsAny<BookFile>())).Callback<BookFile>(x => _added.Add(x));
            Mocker.GetMock<IHistoryService>().Setup(x => x.GetByBook(It.IsAny<int>(), It.IsAny<EntityHistoryEventType?>())).Returns(new List<EntityHistory>());
            Mocker.GetMock<IDiskProvider>().Setup(x => x.FolderWritable(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(x => x.FileExists(It.Is<string>(p => p.Contains("m4b-convert-")))).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(x => x.GetFileSize(It.IsAny<string>())).Returns(1234);

            Mocker.GetMock<IBuildFileNames>()
                .Setup(x => x.BuildBookFileName(It.IsAny<Author>(), It.IsAny<Edition>(), It.IsAny<BookFile>(), It.IsAny<NamingConfig>(), It.IsAny<List<NzbDrone.Core.CustomFormats.CustomFormat>>()))
                .Returns<Author, Edition, BookFile, NamingConfig, List<NzbDrone.Core.CustomFormats.CustomFormat>>((_, _, f, _, _) => f.Recording ?? "main");

            Mocker.GetMock<IBuildFileNames>()
                .Setup(x => x.BuildBookFilePath(It.IsAny<Author>(), It.IsAny<Edition>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns<Author, Edition, string, string>((a, e, name, extension) => (a.Path + "/" + name + "/" + e.Title + extension).AsOsAgnostic());

            Mocker.GetMock<IFfmpegM4bBuilder>()
                .Setup(x => x.BuildM4b(It.IsAny<List<string>>(), It.IsAny<List<string>>(), It.IsAny<M4bTags>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback<List<string>, List<string>, M4bTags, string, string>((files, _, tags, _, _) =>
                {
                    _converted.Add(files);
                    _tags.Add(tags);
                });
        }

        private void GivenFile(string recording, string name, int part, int editionId = 3)
        {
            _library.Add(new BookFile
            {
                Id = _library.Count + 1,
                Path = $"/library/author/{recording ?? "main"}/{name}".AsOsAgnostic(),
                Recording = recording,
                Narrator = recording ?? "Jane Doe",
                EditionId = editionId,
                Part = part,
                Quality = new QualityModel(name.EndsWith(".m4b", StringComparison.Ordinal) ? Quality.M4B : Quality.MP3)
            });
        }

        [Test]
        public void should_never_merge_two_recordings()
        {
            GivenFile(null, "1.mp3", 1);
            GivenFile("Ann Lee", "1.mp3", 1);
            GivenFile(null, "2.mp3", 2);
            GivenFile("Ann Lee", "2.mp3", 2);

            Subject.Execute(new ConvertToM4bCommand { BookId = 7 });

            _converted.Should().HaveCount(2);
            _converted[0].Should().Equal(_library[0].Path, _library[2].Path);
            _converted[1].Should().Equal(_library[1].Path, _library[3].Path);
            _added.Select(x => x.Recording).Should().Equal(null, "Ann Lee");
            _added.Select(x => x.Narrator).Should().Equal("Jane Doe", "Ann Lee");
            _tags.Select(x => x.Narrator).Should().Equal("Jane Doe", "Ann Lee");
            _added.Select(x => x.Path).Should().OnlyHaveUniqueItems();
        }

        [Test]
        public void should_leave_a_recording_that_is_one_m4b_alone()
        {
            GivenFile(null, "Book.m4b", 1);
            GivenFile("Ann Lee", "1.mp3", 1);
            GivenFile("Ann Lee", "2.mp3", 2);

            Subject.Execute(new ConvertToM4bCommand { BookId = 7 });

            _converted.Should().HaveCount(1);
            _added.Single().Recording.Should().Be("Ann Lee");

            Mocker.GetMock<IDeleteMediaFiles>().Verify(x => x.DeleteTrackFile(It.IsAny<Author>(), _library[0]), Times.Never());
        }

        [Test]
        public void should_leave_a_book_that_is_one_m4b_alone()
        {
            GivenFile(null, "Book.m4b", 1);

            Subject.Execute(new ConvertToM4bCommand { BookId = 7 });

            ThenNothingIsTouched();
        }

        [Test]
        public void should_never_merge_two_editions()
        {
            GivenFile(null, "1.mp3", 1);
            GivenFile(null, "full cast 1.mp3", 1, 4);
            GivenFile(null, "2.mp3", 2);
            GivenFile(null, "full cast 2.mp3", 2, 4);

            Subject.Execute(new ConvertToM4bCommand { BookId = 7 });

            _converted.Should().HaveCount(2);
            _converted[0].Should().Equal(_library[0].Path, _library[2].Path);
            _converted[1].Should().Equal(_library[1].Path, _library[3].Path);
            _added.Select(x => x.EditionId).Should().Equal(3, 4);
        }

        [Test]
        public void should_not_overwrite_a_file_that_has_the_new_name()
        {
            GivenFile(null, "Book.m4b", 1);
            GivenFile(null, "Book 2.m4b", 2);

            Mocker.GetMock<IDiskProvider>().Setup(x => x.FileExists(_library[0].Path)).Returns(true);

            Assert.Throws<InvalidOperationException>(() => Subject.Execute(new ConvertToM4bCommand { BookId = 7 }));

            ThenNothingIsTouched();
        }

        private void ThenNothingIsTouched()
        {
            _converted.Should().BeEmpty();
            _added.Should().BeEmpty();

            Mocker.GetMock<IDiskProvider>().Verify(x => x.MoveFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
            Mocker.GetMock<IDeleteMediaFiles>().Verify(x => x.DeleteTrackFile(It.IsAny<Author>(), It.IsAny<BookFile>()), Times.Never());
        }
    }
}
