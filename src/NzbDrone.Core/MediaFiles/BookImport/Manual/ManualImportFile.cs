using System;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.MediaFiles.BookImport.Manual
{
    public enum RecordingImportMode
    {
        // Nobody was asked: the file goes where it already belonged, or replaces the main recording.
        Automatic,

        // Replace one recording and leave the book's others alone.
        Replace,

        // Add the file as a new recording and replace nothing.
        KeepBoth
    }

    public class ManualImportFile : IEquatable<ManualImportFile>
    {
        public string Path { get; set; }
        public int AuthorId { get; set; }
        public int BookId { get; set; }
        public string ForeignEditionId { get; set; }
        public QualityModel Quality { get; set; }
        public int IndexerFlags { get; set; }
        public string DownloadId { get; set; }
        public bool DisableReleaseSwitching { get; set; }

        // With Replace, the name of the recording to replace, null for the main one. With KeepBoth, the name for this one.
        public string Recording { get; set; }
        public RecordingImportMode RecordingMode { get; set; }

        public bool Equals(ManualImportFile other)
        {
            if (other == null)
            {
                return false;
            }

            return Path.PathEquals(other.Path);
        }

        public override bool Equals(object obj)
        {
            if (obj == null)
            {
                return false;
            }

            if (obj.GetType() != GetType())
            {
                return false;
            }

            return Path.PathEquals(((ManualImportFile)obj).Path);
        }

        public override int GetHashCode()
        {
            return Path != null ? Path.GetHashCode() : 0;
        }
    }
}
