using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.MetadataSource.Providers;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.BookTests
{
    [TestFixture]
    public class FillMissingBookInfoServiceFixture : CoreTest<FillMissingBookInfoService>
    {
        private const string Asin = "B0DSCGNTXS";

        private Book _book;
        private Edition _edition;

        [SetUp]
        public void Setup()
        {
            _edition = new Edition { Id = 7, BookId = 3, Isbn13 = "9780062200600", Overview = "Arthur Oakes is a reader.", Monitored = true };
            _book = new Book
            {
                Id = 3,
                Title = "King Sorrow",
                Author = new Author { Metadata = new AuthorMetadata { Name = "Joe Hill" } }
            };

            Mocker.GetMock<IBookService>().Setup(x => x.GetBook(3)).Returns(() => _book);
            Mocker.GetMock<IEditionService>().Setup(x => x.GetEditionsByBook(3)).Returns(() => new List<Edition> { _edition });

            GivenProviders("hardcover", "audible");
            GivenResults("audible");
            GivenResults("hardcover");

            Providers.Setup(x => x.SearchBooks("audible", Asin))
                .Returns(new List<MetadataSearchResult> { new MetadataSearchResult { Asin = Asin, Genres = new List<string> { "Literature & Fiction", "Horror" } } });
        }

        private Mock<IMetadataProviderService> Providers => Mocker.GetMock<IMetadataProviderService>();

        private void GivenProviders(params string[] enabled)
        {
            Providers.Setup(x => x.GetProviderConfigs())
                .Returns(new[] { "hardcover", "audible" }.Select(x => new MetadataProviderConfig { Key = x, Enabled = enabled.Contains(x) }).ToList());
        }

        private void GivenResults(string provider, params MetadataSearchResult[] results)
        {
            Providers.Setup(x => x.SearchBooks(provider, It.Is<string>(q => q != Asin))).Returns(results.ToList());
        }

        private static MetadataSearchResult OnAudible(string title = "King Sorrow", string author = "Joe Hill", string language = "eng", string asin = Asin)
        {
            return new MetadataSearchResult { Title = title, Authors = new List<string> { author }, Language = language, Asin = asin, Description = "From Audible" };
        }

        private static MetadataSearchResult OnHardcover(params string[] genres)
        {
            return new MetadataSearchResult { Title = "King Sorrow", Authors = new List<string> { "Joe Hill" }, Genres = genres.ToList() };
        }

        private void VerifyNothingSaved()
        {
            Mocker.GetMock<IBookService>().Verify(x => x.UpdateMany(It.IsAny<List<Book>>()), Times.Never());
            Mocker.GetMock<IEditionService>().Verify(x => x.UpdateMany(It.IsAny<List<Edition>>()), Times.Never());
        }

        [Test]
        public void should_fill_in_genres_and_language_from_audible()
        {
            GivenResults("audible", OnAudible());

            Subject.Fill(3);

            _book.Genres.Should().Equal("Literature & Fiction", "Horror");
            _edition.Language.Should().Be("eng");
            Mocker.GetMock<IBookService>().Verify(x => x.UpdateMany(It.Is<List<Book>>(b => b.Single() == _book)), Times.Once());
            Mocker.GetMock<IEditionService>().Verify(x => x.UpdateMany(It.Is<List<Edition>>(e => e.Single() == _edition)), Times.Once());
            Providers.Verify(x => x.SearchBooks("hardcover", It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_not_change_what_is_already_known()
        {
            _book.Genres = new List<string> { "Dragons" };
            GivenResults("audible", OnAudible());

            Subject.Fill(3);

            _book.Genres.Should().Equal("Dragons");
            _edition.Overview.Should().Be("Arthur Oakes is a reader.");
            _edition.Asin.Should().BeNull();
            _edition.Language.Should().Be("eng");
        }

        [Test]
        public void should_not_ask_anyone_when_nothing_is_missing()
        {
            _book.Genres = new List<string> { "Horror" };
            _edition.Language = "eng";

            Subject.Fill(3);

            Providers.VerifyNoOtherCalls();
            VerifyNothingSaved();
        }

        [Test]
        public void should_ask_hardcover_for_what_audible_does_not_have()
        {
            GivenResults("hardcover", OnHardcover(), OnHardcover("Horror", "Fiction; Mystery; Crime", " N.Y.)", "Dark Academia"));

            Subject.Fill(3);

            _book.Genres.Should().Equal("Horror", "Dark Academia");
        }

        [TestCase("King Sorrow II", "Joe Hill")]
        [TestCase("Study Guide: King Sorrow", "Joe Hill")]
        [TestCase("King Sorrow", "SuperSummary")]
        public void should_not_use_another_book(string title, string author)
        {
            GivenResults("audible", OnAudible(title, author));

            Subject.Fill(3);

            VerifyNothingSaved();
        }

        [Test]
        public void should_recognise_differently_written_names_and_subtitles()
        {
            _book.Title = "At the Mountains of Madness: A Novel";
            _book.Author.Value.Metadata.Value.Name = "H.P. Lovecraft";

            var result = OnAudible("At the Mountains of Madness", "H. P. Lovecraft");
            result.Subtitle = "A Novel";
            GivenResults("audible", result);

            Subject.Fill(3);

            _book.Genres.Should().NotBeEmpty();
        }

        // German editions keep the title of "King Sorrow" and "Fahrenheit 451".
        [TestCase("9780062200600", true, "eng")]
        [TestCase("9783453274440", true, null)]
        [TestCase("9783453274440", false, null)]
        [TestCase(null, true, null)]
        [TestCase(null, false, "eng")]
        public void should_only_call_an_edition_english_when_that_is_certain(string isbn, bool hasTranslation, string expected)
        {
            _edition.Isbn13 = isbn;
            GivenResults("audible", hasTranslation ? new[] { OnAudible(language: "deu", asin: "B0GH1V1R92"), OnAudible() } : new[] { OnAudible() });

            Subject.Fill(3);

            _edition.Language.Should().Be(expected);
            _book.Genres.Should().Equal("Literature & Fiction", "Horror");
        }

        [Test]
        public void should_not_use_a_translation()
        {
            GivenResults("audible", OnAudible(language: "deu"));

            Subject.Fill(3);

            VerifyNothingSaved();
        }

        [Test]
        public void should_only_ask_providers_that_are_enabled()
        {
            GivenProviders("hardcover");
            GivenResults("audible", OnAudible());

            Subject.Fill(3);

            Providers.Verify(x => x.SearchBooks("audible", It.IsAny<string>()), Times.Never());
            Providers.Verify(x => x.SearchBooks("hardcover", "King Sorrow Joe Hill"), Times.Once());
        }

        [Test]
        public void should_not_overwrite_info_that_arrived_during_the_lookup()
        {
            Providers.Setup(x => x.SearchBooks("audible", "King Sorrow Joe Hill"))
                .Callback(() => _book = new Book { Id = 3, Title = "King Sorrow", Genres = new List<string> { "Fantasy" }, Author = _book.Author })
                .Returns(new List<MetadataSearchResult> { OnAudible() });

            Subject.Fill(3);

            _book.Genres.Should().Equal("Fantasy");
            Mocker.GetMock<IBookService>().Verify(x => x.UpdateMany(It.IsAny<List<Book>>()), Times.Never());
        }

        [Test]
        public void should_never_fail_the_add_or_refresh_it_is_part_of()
        {
            Providers.Setup(x => x.SearchBooks("audible", It.IsAny<string>())).Throws(new InvalidOperationException());

            Subject.Fill(3);

            VerifyNothingSaved();
            ExceptionVerification.ExpectedWarns(1);
        }
    }
}
