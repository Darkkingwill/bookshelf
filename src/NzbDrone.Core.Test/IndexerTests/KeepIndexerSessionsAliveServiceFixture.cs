using System;
using System.Collections.Generic;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.IndexerTests
{
    [TestFixture]
    public class KeepIndexerSessionsAliveServiceFixture : CoreTest<KeepIndexerSessionsAliveService>
    {
        [Test]
        public void should_check_every_indexer_with_a_session_even_when_one_fails()
        {
            var failing = GivenIndexer();
            var working = GivenIndexer();
            var other = new Mock<IIndexer>(MockBehavior.Strict);

            failing.Setup(s => s.KeepSessionAlive()).Throws(new InvalidOperationException("no connection"));

            Mocker.GetMock<IIndexerFactory>()
                .Setup(f => f.GetAvailableProviders())
                .Returns(new List<IIndexer> { (IIndexer)failing.Object, other.Object, (IIndexer)working.Object });

            Subject.Execute(new KeepIndexerSessionsAliveCommand());

            working.Verify(s => s.KeepSessionAlive(), Times.Once());
            ExceptionVerification.ExpectedWarns(1);
        }

        private static Mock<IKeepSessionAlive> GivenIndexer()
        {
            var indexer = new Mock<IIndexer>();
            indexer.SetupGet(i => i.Definition).Returns(new IndexerDefinition { Name = "Indexer" });

            return indexer.As<IKeepSessionAlive>();
        }
    }
}
