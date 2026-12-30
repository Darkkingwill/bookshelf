using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.BookImport.Specifications;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles.BookImport.Specifications
{
    [TestFixture]
    public class DifferentRecordingSpecificationFixture : CoreTest<DifferentRecordingSpecification>
    {
        private static LocalEdition GivenCopy(RecordingMatchType? type, bool newDownload = true)
        {
            var match = type == null ? null : new RecordingMatch
            {
                Type = type.Value,
                Narrator = "Ann Lee",
                Duration = 55 * 3600,
                Existing = new List<RecordingInfo> { new RecordingInfo { Narrator = "Jane Doe", Duration = 47 * 3600 } }
            };

            return new LocalEdition(new List<LocalBook> { new LocalBook { Path = "copy.m4b", RecordingMatch = match } }) { NewDownload = newDownload };
        }

        [Test]
        public void should_not_replace_another_recording_without_asking()
        {
            var decision = Subject.IsSatisfiedBy(GivenCopy(RecordingMatchType.Different), null);

            decision.Accepted.Should().BeFalse();
            decision.Reason.Should().StartWith(DifferentRecordingSpecification.RejectionPrefix);
            decision.Reason.Should().ContainAll("read by Ann Lee, 55 h 0 min", "read by Jane Doe, 47 h 0 min");
        }

        [TestCase(RecordingMatchType.NoFiles)]
        [TestCase(RecordingMatchType.Same)]
        [TestCase(RecordingMatchType.Unknown)]
        [TestCase(null)]
        public void should_accept_anything_else(RecordingMatchType? type)
        {
            Subject.IsSatisfiedBy(GivenCopy(type), null).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_accept_what_a_library_scan_finds()
        {
            Subject.IsSatisfiedBy(GivenCopy(RecordingMatchType.Different, false), null).Accepted.Should().BeTrue();
        }
    }
}
