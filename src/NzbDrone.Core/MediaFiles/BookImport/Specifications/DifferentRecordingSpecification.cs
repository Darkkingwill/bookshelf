using System.Linq;
using NLog;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.MediaFiles.BookImport.Specifications
{
    // Importing replaces what the library has, so another reading of the same book is never imported on its own.
    // Somebody has to say, in the manual import, whether to keep both or which one goes.
    public class DifferentRecordingSpecification : IImportDecisionEngineSpecification<LocalEdition>
    {
        public const string RejectionPrefix = "Different recording of a book you already have";

        private readonly Logger _logger;

        public DifferentRecordingSpecification(Logger logger)
        {
            _logger = logger;
        }

        public Decision IsSatisfiedBy(LocalEdition item, DownloadClientItem downloadClientItem)
        {
            var match = item.LocalBooks.Select(x => x.RecordingMatch).FirstOrDefault(x => x != null);

            if (!item.NewDownload || match?.Type != RecordingMatchType.Different)
            {
                return Decision.Accept();
            }

            var incoming = new RecordingInfo { Narrator = match.Narrator, Duration = match.Duration };
            var existing = string.Join("; ", match.Existing.Select(x => x.ToString()));

            _logger.Debug("{0} is another recording ({1}) than the library has ({2})", item, incoming, existing);

            return Decision.Reject($"{RejectionPrefix}. This one: {incoming}. In your library: {existing}. Use manual import to keep both or to replace one");
        }
    }
}
