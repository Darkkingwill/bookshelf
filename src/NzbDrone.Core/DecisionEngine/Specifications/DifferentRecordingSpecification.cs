using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.DecisionEngine.Specifications
{
    // A release read by somebody else is not an upgrade of the recording in the library, and it could not be
    // imported without asking. It is only downloaded when somebody picks it in an interactive search.
    public class DifferentRecordingSpecification : IDecisionEngineSpecification
    {
        private readonly IMediaFileService _mediaFileService;
        private readonly IBookRecordingService _bookRecordingService;
        private readonly Logger _logger;

        public DifferentRecordingSpecification(IMediaFileService mediaFileService,
                                               IBookRecordingService bookRecordingService,
                                               Logger logger)
        {
            _mediaFileService = mediaFileService;
            _bookRecordingService = bookRecordingService;
            _logger = logger;
        }

        public SpecificationPriority Priority => SpecificationPriority.Disk;
        public RejectionType Type => RejectionType.Permanent;

        public virtual Decision IsSatisfiedBy(RemoteBook subject, SearchCriteriaBase searchCriteria)
        {
            if (searchCriteria?.InteractiveSearch == true)
            {
                return Decision.Accept();
            }

            var narrator = AudiobookTagText.ParseNarrator(subject.Release?.Title);

            if (narrator.IsNullOrWhiteSpace())
            {
                return Decision.Accept();
            }

            foreach (var book in subject.Books)
            {
                var recordings = _bookRecordingService.GetRecordings(_mediaFileService.GetFilesByBook(book.Id));
                var match = _bookRecordingService.FindMatch(narrator, 0, recordings);

                if (match.Type == RecordingMatchType.Different)
                {
                    var existing = string.Join("; ", recordings.Select(x => x.ToString()));

                    _logger.Debug("Release is read by {0}, the library has {1}", match.Narrator, existing);

                    return Decision.Reject("Different recording, read by {0}. In your library: {1}", match.Narrator, existing);
                }
            }

            return Decision.Accept();
        }
    }
}
