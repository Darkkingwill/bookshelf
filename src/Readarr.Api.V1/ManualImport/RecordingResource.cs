using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Qualities;

namespace Readarr.Api.V1.ManualImport
{
    public class RecordingResource
    {
        // Null is the book's main recording
        public string Name { get; set; }
        public string Narrator { get; set; }

        // Seconds, null when it is not known
        public int? Duration { get; set; }
        public long Size { get; set; }
        public QualityModel Quality { get; set; }
        public int FileCount { get; set; }
    }

    public static class RecordingResourceMapper
    {
        public static RecordingResource ToResource(this RecordingInfo model)
        {
            if (model == null)
            {
                return null;
            }

            return new RecordingResource
            {
                Name = model.Name,
                Narrator = model.Narrator,
                Duration = model.Duration > 0 ? model.Duration : null,
                Size = model.Size,
                Quality = model.Quality,
                FileCount = model.Files.Count
            };
        }
    }
}
