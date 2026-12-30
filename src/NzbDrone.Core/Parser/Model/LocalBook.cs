using System;
using System.Collections.Generic;
using NzbDrone.Core.Books;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.BookImport.Identification;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.Parser.Model
{
    public class LocalBook
    {
        public string Path { get; set; }
        public int Part { get; set; }
        public int PartCount { get; set; }
        public long Size { get; set; }
        public DateTime Modified { get; set; }
        public ParsedTrackInfo FileTrackInfo { get; set; }
        public ParsedBookInfo FolderTrackInfo { get; set; }
        public ParsedBookInfo DownloadClientBookInfo { get; set; }
        public List<string> AcoustIdResults { get; set; }
        public Author Author { get; set; }
        public Book Book { get; set; }
        public Edition Edition { get; set; }
        public Distance Distance { get; set; }
        public QualityModel Quality { get; set; }
        public IndexerFlags IndexerFlags { get; set; }
        public bool ExistingFile { get; set; }
        public bool AdditionalFile { get; set; }
        public bool SceneSource { get; set; }
        public string ReleaseGroup { get; set; }
        public string SceneName { get; set; }

        // The recording of the book this file belongs to, or replaces. Null is the main recording.
        public string Recording { get; set; }
        public string Narrator { get; set; }
        public RecordingMatch RecordingMatch { get; set; }

        // Somebody chose to replace the recording, so its files go even when this one is already in the library.
        public bool ReplaceRecording { get; set; }

        // Every file of the same import; those can be in the library already and are never what this one replaces.
        public List<string> ImportedPaths { get; set; }

        public override string ToString()
        {
            return Path;
        }
    }
}
