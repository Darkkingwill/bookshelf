using System.Collections.Generic;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.MediaFiles
{
    // One recording of a book as it is in the library: the files that share a recording name.
    public class RecordingInfo
    {
        // Null is the book's main recording.
        public string Name { get; set; }
        public string Narrator { get; set; }

        // Seconds, zero when it is not known.
        public int Duration { get; set; }
        public long Size { get; set; }
        public QualityModel Quality { get; set; }
        public List<BookFile> Files { get; set; }

        public override string ToString()
        {
            var details = new List<string>();

            if (Narrator != null)
            {
                details.Add($"read by {Narrator}");
            }

            if (BookRecording.FormatLength(Duration) is string length)
            {
                details.Add(length);
            }

            if (Quality?.Quality != null)
            {
                details.Add(Quality.Quality.Name);
            }

            var text = string.Join(", ", details);

            return Name == null ? text : $"'{Name}' {text}".TrimEnd();
        }
    }

    public enum RecordingMatchType
    {
        // The book has no files yet.
        NoFiles,

        // The same reading as the recording in the library.
        Same,

        // Neither the narrator nor the length says whether it is the same reading.
        Unknown,

        // Another reading than every recording in the library.
        Different
    }

    // What an incoming copy of a book is, next to the recordings the library already has.
    public class RecordingMatch
    {
        public RecordingMatchType Type { get; set; }

        // The recording the copy would replace. Null when there are no files, or when it is none of them.
        public RecordingInfo Recording { get; set; }

        // Both the narrator and the length agree, so there is nothing to ask.
        public bool IsCertain { get; set; }

        public string Narrator { get; set; }
        public int Duration { get; set; }
        public List<RecordingInfo> Existing { get; set; } = new List<RecordingInfo>();
    }
}
