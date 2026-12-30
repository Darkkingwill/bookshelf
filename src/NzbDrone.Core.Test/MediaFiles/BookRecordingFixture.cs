using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.MediaFiles;

namespace NzbDrone.Core.Test.MediaFiles
{
    [TestFixture]
    public class BookRecordingFixture
    {
        [TestCase("Michael C. Hall", "Michael C. Hall")]
        [TestCase("  Michael   C. Hall ", "Michael C. Hall")]
        [TestCase("{Full Cast}", "Full Cast")]
        [TestCase("", null)]
        [TestCase("  ", null)]
        [TestCase("{}", null)]
        [TestCase(null, null)]
        public void should_clean_a_name(string name, string expected)
        {
            BookRecording.CleanName(name).Should().Be(expected);
        }

        [Test]
        public void should_not_let_a_name_leave_its_folder()
        {
            BookRecording.CleanName("../a/b\\c").Should().NotContainAny("/", "\\");
        }

        [Test]
        public void should_cut_a_name_that_is_too_long_for_a_folder()
        {
            BookRecording.CleanName(new string('a', 300)).Length.Should().BeLessOrEqualTo(80);
        }

        [TestCase("/media/Stephen King/Pet Sematary {Michael C. Hall}/Pet Sematary.m4b", "Michael C. Hall")]
        [TestCase("/media/Stephen King/Pet Sematary/Pet Sematary.m4b", null)]
        [TestCase("/media/Stephen King/{Michael C. Hall}/Pet Sematary.m4b", null)]
        [TestCase("/media/Stephen King {King}/Pet Sematary/Pet Sematary.m4b", null)]
        [TestCase("", null)]
        [TestCase(null, null)]
        public void should_read_the_name_from_the_book_folder(string path, string expected)
        {
            BookRecording.NameFromFolder(path).Should().Be(expected);
        }

        [TestCase("Pet Sematary", null, "Pet Sematary")]
        [TestCase("Pet Sematary", "Michael C. Hall", "Pet Sematary {Michael C. Hall}")]
        [TestCase("The Graveyard Book (Full-Cast Production)", "Full-Cast Production", "The Graveyard Book (Full-Cast Production)")]
        public void should_add_the_name_to_a_folder(string folder, string recording, string expected)
        {
            BookRecording.AddToFolder(folder, recording).Should().Be(expected);
        }

        [TestCase("Pet Sematary {Michael C. Hall}", "Pet Sematary")]
        [TestCase("Pet Sematary", "Pet Sematary")]
        [TestCase(null, null)]
        public void should_take_the_name_off_a_folder(string folder, string expected)
        {
            BookRecording.RemoveFromFolder(folder).Should().Be(expected);
        }

        [TestCase("Read by Jane Doe", "Jane Doe")]
        [TestCase("Narrated by: Jane Doe", "Jane Doe")]
        [TestCase("Jane Doe,", "Jane Doe")]
        [TestCase("Various", null)]
        [TestCase("Unknown", null)]
        [TestCase("", null)]
        [TestCase(null, null)]
        public void should_clean_a_narrator(string narrator, string expected)
        {
            BookRecording.CleanNarrator(narrator).Should().Be(expected);
        }

        [TestCase("Michael C. Hall", "michael c hall", true)]
        [TestCase("Jane Doe, John Roe", "John Roe & Jane Doe", true)]
        [TestCase("Jane Doe", "Jane Doe, John Roe", true)]
        [TestCase("Zoë Smith", "Zoe Smith", true)]
        [TestCase("Michael C. Hall", "Stephen King", false)]
        [TestCase("Jane Doe, John Roe", "Jane Doe, Ann Lee", false)]
        [TestCase("Jane Doe", null, null)]
        [TestCase("Various", "Jane Doe", null)]
        public void should_compare_narrators(string first, string second, bool? expected)
        {
            BookRecording.IsSameNarrator(first, second).Should().Be(expected);
            BookRecording.IsSameNarrator(second, first).Should().Be(expected);
        }

        [TestCase(36000, 36100, true)]
        [TestCase(36000, 37700, true)]
        [TestCase(36000, 39000, false)]
        [TestCase(600, 700, true)]
        [TestCase(600, 900, false)]
        [TestCase(36000, 0, null)]
        [TestCase(null, 36000, null)]
        public void should_compare_lengths(int? first, int? second, bool? expected)
        {
            BookRecording.IsSameLength(first, second).Should().Be(expected);
            BookRecording.IsSameLength(second, first).Should().Be(expected);
        }

        [TestCase(56460, "15 h 41 min")]
        [TestCase(2700, "45 min")]
        [TestCase(20, "1 min")]
        [TestCase(0, null)]
        [TestCase(null, null)]
        public void should_write_a_length(int? seconds, string expected)
        {
            BookRecording.FormatLength(seconds).Should().Be(expected);
        }

        private static List<BookFile> GivenFiles()
        {
            return new List<BookFile>
            {
                new BookFile { Id = 1, Narrator = "Jane Doe" },
                new BookFile { Id = 2, Narrator = "Ann Lee", Recording = "Ann Lee" }
            };
        }

        [TestCase("Book by Author, narrated by Ann Lee [ENG / M4B]", 2)]
        [TestCase("Book by Author, narrated by Jane Doe [ENG / M4B]", 1)]
        [TestCase("Book by Author, narrated by Bob Ray [ENG / M4B]", 1)]
        [TestCase("Book by Author [ENG / M4B]", 1)]
        [TestCase(null, 1)]
        public void should_compare_a_release_with_one_recording(string title, int expectedId)
        {
            BookRecording.FilesForRelease(GivenFiles(), title).Select(x => x.Id).Should().Equal(expectedId);
        }

        [Test]
        public void should_compare_a_release_with_everything_when_there_is_no_main_recording()
        {
            var files = GivenFiles();
            files[0].Recording = "Jane Doe";

            BookRecording.FilesForRelease(files, "Book by Author [ENG / M4B]").Should().HaveCount(2);
        }

        [Test]
        public void should_compare_a_release_with_all_files_when_there_is_one_recording()
        {
            var files = new List<BookFile> { new BookFile { Id = 1 }, new BookFile { Id = 2 } };

            BookRecording.FilesForRelease(files, "Book by Author, narrated by Ann Lee").Should().HaveCount(2);
            BookRecording.FilesForRelease(null, "Book by Author").Should().BeEmpty();
        }

        [TestCase("Bob Ray", true)]
        [TestCase("ann lee", false)]
        [TestCase(null, false)]
        [TestCase("Full Cast", false)]
        public void should_refuse_a_name_that_is_in_use(string name, bool isFine)
        {
            var files = GivenFiles();
            files[0].Edition = new Edition { Title = "Book (Full Cast)" };

            var problem = BookRecording.FindNameProblem(name, files);

            if (isFine)
            {
                problem.Should().BeNull();
            }
            else
            {
                problem.Should().NotBeNullOrEmpty();
            }
        }
    }
}
