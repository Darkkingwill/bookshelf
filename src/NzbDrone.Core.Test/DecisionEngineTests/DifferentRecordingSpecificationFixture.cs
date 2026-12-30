using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.DecisionEngineTests
{
    [TestFixture]
    public class DifferentRecordingSpecificationFixture : CoreTest<DifferentRecordingSpecification>
    {
        private List<BookFile> _files;

        [SetUp]
        public void Setup()
        {
            _files = new List<BookFile> { GivenFile(null, "Jane Doe") };

            Mocker.GetMock<IMediaFileService>()
                .Setup(x => x.GetFilesByBook(7))
                .Returns(() => _files);

            Mocker.SetConstant<IBookRecordingService>(Mocker.Resolve<BookRecordingService>());
        }

        private static BookFile GivenFile(string recording, string narrator)
        {
            return new BookFile
            {
                Path = "/library/book.m4b",
                Recording = recording,
                Narrator = narrator,
                Quality = new QualityModel(Quality.M4B),
                MediaInfo = new MediaInfoModel { AudioDuration = 3600 }
            };
        }

        private static RemoteBook GivenRelease(string title)
        {
            return new RemoteBook
            {
                Release = new ReleaseInfo { Title = title },
                Books = new List<Book> { new Book { Id = 7 } }
            };
        }

        [TestCase("Book by Author, narrated by Ann Lee [ENG / M4B]", false)]
        [TestCase("Book by Author, narrated by Jane Doe [ENG / M4B]", true)]
        [TestCase("Book by Author [ENG / M4B]", true)]
        public void should_not_download_another_recording_on_its_own(string title, bool expected)
        {
            Subject.IsSatisfiedBy(GivenRelease(title), null).Accepted.Should().Be(expected);
            Subject.IsSatisfiedBy(GivenRelease(title), new BookSearchCriteria()).Accepted.Should().Be(expected);
        }

        [Test]
        public void should_let_somebody_pick_another_recording()
        {
            Subject.IsSatisfiedBy(GivenRelease("Book by Author, narrated by Ann Lee [ENG / M4B]"), new BookSearchCriteria { InteractiveSearch = true }).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_download_the_first_copy_of_a_book()
        {
            _files.Clear();

            Subject.IsSatisfiedBy(GivenRelease("Book by Author, narrated by Ann Lee [ENG / M4B]"), null).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_download_a_better_copy_of_an_additional_recording()
        {
            _files.Add(GivenFile("Ann Lee", "Ann Lee"));

            Subject.IsSatisfiedBy(GivenRelease("Book by Author, narrated by Ann Lee [ENG / M4B]"), null).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_accept_when_the_narrator_in_the_library_is_not_known()
        {
            _files = new List<BookFile> { GivenFile(null, string.Empty) };

            Subject.IsSatisfiedBy(GivenRelease("Book by Author, narrated by Ann Lee [ENG / M4B]"), null).Accepted.Should().BeTrue();
        }
    }
}
