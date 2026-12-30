using System.Collections.Generic;
using NzbDrone.Core.Qualities;

namespace Readarr.Api.V1.BookFiles
{
    public class BookFileListResource
    {
        public List<int> BookFileIds { get; set; }
        public QualityModel Quality { get; set; }
        public int? EditionId { get; set; }

        // Null leaves them as they are. An empty recording is the main one.
        public string Recording { get; set; }
        public string Narrator { get; set; }
    }
}
