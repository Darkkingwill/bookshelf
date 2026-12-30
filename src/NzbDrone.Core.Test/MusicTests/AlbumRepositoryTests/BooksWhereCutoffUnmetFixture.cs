using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MusicTests.AlbumRepositoryTests
{
    [TestFixture]
    public class BooksWhereCutoffUnmetFixture : DbTest<BookRepository, Book>
    {
        private Edition _edition;

        [SetUp]
        public void Setup()
        {
            var metadata = new AuthorMetadata { ForeignAuthorId = "1", TitleSlug = "author", Name = "Author", SortName = "author", NameLastFirst = "author", SortNameLastFirst = "author" };
            Db.Insert(metadata);

            var profile = new QualityProfile { Id = 0, Name = "Audiobooks", Cutoff = Quality.M4B.Id, Items = Qualities.QualityFixture.GetDefaultQualities() };
            Db.Insert(profile);

            var author = new Author { AuthorMetadataId = metadata.Id, CleanName = "author", Path = "/library/author", Monitored = true, QualityProfileId = profile.Id };
            Db.Insert(author);

            var book = new Book { AuthorMetadataId = metadata.Id, ForeignBookId = "1", TitleSlug = "book", Title = "Book", CleanTitle = "book", Monitored = true };
            Db.Insert(book);

            _edition = new Edition { BookId = book.Id, ForeignEditionId = "1", TitleSlug = "book", Title = "Book", Monitored = true };
            Db.Insert(_edition);
        }

        private void GivenFile(string recording, Quality quality)
        {
            Db.Insert(new BookFile
            {
                EditionId = _edition.Id,
                Path = $"/library/author/{recording ?? "main"}/book",
                Recording = recording,
                Quality = new QualityModel(quality)
            });
        }

        private List<Book> WhenSearchingBelowCutoff()
        {
            var spec = new PagingSpec<Book> { Page = 1, PageSize = 10, SortKey = "Books.Id", SortDirection = SortDirection.Ascending };
            var belowCutoff = new List<QualitiesBelowCutoff> { new QualitiesBelowCutoff(Db.All<QualityProfile>().Single().Id, new[] { Quality.MP3.Id }) };

            return Subject.BooksWhereCutoffUnmet(spec, belowCutoff).Records;
        }

        [Test]
        public void should_want_a_better_main_recording()
        {
            GivenFile(null, Quality.MP3);
            GivenFile("Ann Lee", Quality.M4B);

            WhenSearchingBelowCutoff().Should().HaveCount(1);
        }

        [Test]
        public void should_not_want_a_better_copy_because_of_an_additional_recording()
        {
            GivenFile(null, Quality.M4B);
            GivenFile("Ann Lee", Quality.MP3);

            WhenSearchingBelowCutoff().Should().BeEmpty();
        }
    }
}
