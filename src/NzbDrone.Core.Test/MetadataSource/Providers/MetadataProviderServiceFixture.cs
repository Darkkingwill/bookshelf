using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource.Providers;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MetadataSource.Providers
{
    [TestFixture]
    public class MetadataProviderServiceFixture : CoreTest<MetadataProviderService>
    {
        private Mock<IMetadataProvider> _hardcover;
        private Mock<IMetadataProvider> _audible;

        [SetUp]
        public void Setup()
        {
            _hardcover = GivenProvider("hardcover");
            _audible = GivenProvider("audible");

            Mocker.SetConstant<IEnumerable<IMetadataProvider>>(new[] { _hardcover.Object, _audible.Object });

            Mocker.GetMock<IConfigService>()
                .Setup(x => x.GetMetadataProviderConfigs())
                .Returns(new List<MetadataProviderConfig>
                {
                    new MetadataProviderConfig { Key = "hardcover", Enabled = true, Priority = 0 },
                    new MetadataProviderConfig { Key = "audible", Enabled = true, Priority = 1 }
                });
        }

        private static Mock<IMetadataProvider> GivenProvider(string key)
        {
            var provider = new Mock<IMetadataProvider>();
            provider.SetupGet(x => x.Key).Returns(key);

            return provider;
        }

        private static MetadataSearchResult Result(string id, string title, string author)
        {
            return new MetadataSearchResult { ForeignId = id, Title = title, Authors = new List<string> { author } };
        }

        private static List<MetadataSearchResult> GreatCourses()
        {
            return Enumerable.Range(1, 6).Select(i => Result(i.ToString(), $"The Great Courses: Subject {i}", "Somebody")).ToList();
        }

        [Test]
        public void should_ask_the_next_provider_when_the_first_only_found_other_books()
        {
            const string query = "great courses neuroscience everyday life";

            _hardcover.Setup(x => x.SearchBooks(query)).Returns(GreatCourses());
            _audible.Setup(x => x.SearchBooks(query)).Returns(new List<MetadataSearchResult> { Result("1629976695", "Neuroscience of Everyday Life", "The Great Courses") });

            Subject.SearchBooks(query).First().ForeignId.Should().Be("1629976695");
        }

        [Test]
        public void should_stop_at_the_first_provider_that_has_the_book()
        {
            const string query = "butchers masquerade matt dinniman";

            _hardcover.Setup(x => x.SearchBooks(query)).Returns(GreatCourses().Append(Result("7", "The Butcher's Masquerade", "Matt Dinniman")).ToList());

            Subject.SearchBooks(query).First().ForeignId.Should().Be("7");

            _audible.Verify(x => x.SearchBooks(It.IsAny<string>()), Times.Never());
        }
    }
}
