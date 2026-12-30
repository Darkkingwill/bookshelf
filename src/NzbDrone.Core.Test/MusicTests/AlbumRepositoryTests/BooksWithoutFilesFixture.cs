using System;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MusicTests.AlbumRepositoryTests
{
    [TestFixture]
    public class BooksWithoutFilesFixture : DbTest<BookRepository, Book>
    {
        private Edition _selected;
        private Edition _other;

        [SetUp]
        public void Setup()
        {
            var metadata = new AuthorMetadata { ForeignAuthorId = "1", TitleSlug = "author", Name = "Author", SortName = "author", NameLastFirst = "author", SortNameLastFirst = "author" };
            Db.Insert(metadata);

            Db.Insert(new Author { AuthorMetadataId = metadata.Id, CleanName = "author", Path = "/library/author", Monitored = true });

            var book = new Book { AuthorMetadataId = metadata.Id, ForeignBookId = "1", TitleSlug = "book", Title = "Book", CleanTitle = "book", Monitored = true, ReleaseDate = DateTime.UtcNow.AddYears(-1) };
            Db.Insert(book);

            _selected = new Edition { BookId = book.Id, ForeignEditionId = "1", TitleSlug = "book-1", Title = "Book", Monitored = true };
            Db.Insert(_selected);

            _other = new Edition { BookId = book.Id, ForeignEditionId = "2", TitleSlug = "book-2", Title = "Book: A Novel", Monitored = false };
            Db.Insert(_other);
        }

        private void GivenFile(Edition edition)
        {
            Db.Insert(new BookFile { EditionId = edition.Id, Path = $"/library/author/{edition.Id}/book.m4b", Quality = new QualityModel(Quality.M4B) });
        }

        private PagingSpec<Book> WhenListingMissing()
        {
            return Subject.BooksWithoutFiles(new PagingSpec<Book> { Page = 1, PageSize = 10, SortKey = "Books.Id", SortDirection = SortDirection.Ascending });
        }

        [Test]
        public void should_list_a_book_without_files_once()
        {
            var result = WhenListingMissing();

            result.Records.Should().HaveCount(1);
            result.TotalRecords.Should().Be(1);
        }

        [Test]
        public void should_not_list_a_book_with_a_file_on_the_selected_edition()
        {
            GivenFile(_selected);

            var result = WhenListingMissing();

            result.Records.Should().BeEmpty();
            result.TotalRecords.Should().Be(0);
        }

        [Test]
        public void should_not_list_a_book_with_a_file_on_another_edition()
        {
            GivenFile(_other);

            var result = WhenListingMissing();

            result.Records.Should().BeEmpty();
            result.TotalRecords.Should().Be(0);
        }

        [Test]
        public void should_still_list_a_book_when_there_are_unmapped_files()
        {
            Db.Insert(new BookFile { EditionId = 0, Path = "/library/author/unmapped/book.m4b", Quality = new QualityModel(Quality.M4B) });

            WhenListingMissing().Records.Should().HaveCount(1);
        }
    }
}
