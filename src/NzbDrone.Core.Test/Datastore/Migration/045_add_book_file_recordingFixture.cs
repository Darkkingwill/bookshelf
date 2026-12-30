using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class add_book_file_recordingFixture : MigrationTest<add_book_file_recording>
    {
        [Test]
        public void should_keep_existing_files_as_the_main_recording_with_nothing_known_about_them()
        {
            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("BookFiles").Row(new
                {
                    EditionId = 7,
                    Quality = "{}",
                    Size = 1234L,
                    DateAdded = new DateTime(2026, 1, 2),
                    Path = "/media/audiobooks/a/b.m4b",
                    IndexerFlags = 0,
                    Part = 1
                });
            });

            var bookFiles = db.Query<BookFile45>("SELECT \"Path\", \"Recording\", \"Narrator\" FROM \"BookFiles\"");

            bookFiles.Should().HaveCount(1);
            bookFiles.First().Path.Should().Be("/media/audiobooks/a/b.m4b");
            bookFiles.First().Recording.Should().BeNull();
            bookFiles.First().Narrator.Should().BeNull();
        }
    }

    public class BookFile45
    {
        public string Path { get; set; }
        public string Recording { get; set; }
        public string Narrator { get; set; }
    }
}
