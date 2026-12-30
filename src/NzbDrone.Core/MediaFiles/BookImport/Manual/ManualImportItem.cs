using System.Collections.Generic;
using NzbDrone.Core.Books;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.MediaFiles.BookImport.Manual
{
    public class ManualImportItem : ModelBase
    {
        public ManualImportItem()
        {
            CustomFormats = new List<CustomFormat>();
            ExistingRecordings = new List<RecordingInfo>();
        }

        public string Path { get; set; }
        public string Name { get; set; }
        public long Size { get; set; }
        public Author Author { get; set; }
        public Book Book { get; set; }
        public Edition Edition { get; set; }
        public QualityModel Quality { get; set; }
        public string ReleaseGroup { get; set; }
        public string DownloadId { get; set; }
        public List<CustomFormat> CustomFormats { get; set; }
        public int IndexerFlags { get; set; }
        public IEnumerable<Rejection> Rejections { get; set; }
        public ParsedTrackInfo Tags { get; set; }
        public bool AdditionalFile { get; set; }
        public bool ReplaceExistingFiles { get; set; }
        public bool DisableReleaseSwitching { get; set; }

        // Who reads this copy and how long it is, all of its files together
        public string Narrator { get; set; }
        public int Duration { get; set; }

        // What the library already has of the book, and what importing this copy does to it. When it is not clear
        // that the copy is one of those recordings, somebody has to choose before it can be imported.
        public List<RecordingInfo> ExistingRecordings { get; set; }
        public string Recording { get; set; }
        public RecordingImportMode RecordingMode { get; set; }
        public bool NeedsRecordingChoice { get; set; }
    }
}
