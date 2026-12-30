using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Organizer;

namespace NzbDrone.Core.MediaFiles
{
    // One book can exist in several recordings: other narrators, a full cast, an anniversary edition. The main
    // recording has no name and its files stay where the naming format puts them. Every additional recording has
    // a name, and its files live in their own "Book Title {Name}" folder, which Audiobookshelf reads as narrator.
    public static class BookRecording
    {
        private const int MaximumNameLength = 80;

        // Two rips of one recording differ by an intro or some silence; another reading differs by far more.
        private const double LengthTolerance = 0.05;
        private const int MinimumLengthTolerance = 180;

        private static readonly Regex FolderNameRegex = new Regex(@"^.*\S \{(?<name>[^{}]+)\}$", RegexOptions.Compiled);
        private static readonly Regex ReadByRegex = new Regex(@"^\s*(?:read|narrated|performed)\s+by\s*:?\s+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex NarratorSeparatorRegex = new Regex(@"[,;&/|]|\band\b|\bwith\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex WhitespaceRegex = new Regex(@"\s+", RegexOptions.Compiled);

        private static readonly HashSet<string> PlaceholderNarrators = new HashSet<string> { "various", "variousnarrators", "unknown", "unknownnarrator", "none", "na", "others", "more", "etal" };

        // The name as it is stored and as it appears in the folder. Null is the main recording.
        public static string CleanName(string name)
        {
            if (name.IsNullOrWhiteSpace())
            {
                return null;
            }

            var cleaned = name.Replace('{', ' ').Replace('}', ' ');
            cleaned = WhitespaceRegex.Replace(cleaned, " ").Trim();
            cleaned = FileNameBuilder.CleanFileName(cleaned).Trim();

            if (cleaned.Length > MaximumNameLength)
            {
                cleaned = cleaned.Substring(0, MaximumNameLength).Trim();
            }

            return cleaned.IsNullOrWhiteSpace() ? null : cleaned;
        }

        public static bool IsSame(string first, string second)
        {
            return string.Equals(CleanName(first), CleanName(second), StringComparison.OrdinalIgnoreCase);
        }

        // "Pet Sematary {Michael C. Hall}/Pet Sematary.m4b" -> "Michael C. Hall"
        public static string NameFromFolder(string filePath)
        {
            var folder = filePath.IsNullOrWhiteSpace() ? null : Path.GetFileName(Path.GetDirectoryName(filePath));

            if (folder.IsNullOrWhiteSpace())
            {
                return null;
            }

            var match = FolderNameRegex.Match(folder);

            return match.Success ? CleanName(match.Groups["name"].Value) : null;
        }

        public static string AddToFolder(string folderName, string recording)
        {
            var name = CleanName(recording);

            return name == null || IsInTitle(folderName, name) ? folderName : $"{folderName} {{{name}}}";
        }

        // A title that already ends in the recording's name, "The Graveyard Book (Full-Cast Production)", says it once.
        public static bool IsInTitle(string title, string recording)
        {
            var name = CleanName(recording);

            return title.IsNotNullOrWhiteSpace() &&
                   name != null &&
                   new[] { $"({name})", $"[{name}]", $"{{{name}}}" }.Any(x => title.TrimEnd().EndsWith(x, StringComparison.OrdinalIgnoreCase));
        }

        public static string RemoveFromFolder(string folderName)
        {
            if (folderName.IsNullOrWhiteSpace())
            {
                return folderName;
            }

            var match = FolderNameRegex.Match(folderName);

            return match.Success ? folderName.Substring(0, match.Groups["name"].Index - 1).TrimEnd() : folderName;
        }

        public static string CleanNarrator(string narrator)
        {
            if (narrator.IsNullOrWhiteSpace())
            {
                return null;
            }

            var cleaned = WhitespaceRegex.Replace(ReadByRegex.Replace(narrator, string.Empty), " ").Trim(' ', ',', ';');

            return cleaned.IsNullOrWhiteSpace() || PlaceholderNarrators.Contains(Normalize(cleaned)) ? null : cleaned;
        }

        // Null when either side names nobody. A list that contains the other one is the same recording:
        // many files only name the lead narrator.
        public static bool? IsSameNarrator(string first, string second)
        {
            var firstNames = NarratorNames(first);
            var secondNames = NarratorNames(second);

            if (!firstNames.Any() || !secondNames.Any())
            {
                return null;
            }

            return firstNames.IsSubsetOf(secondNames) || secondNames.IsSubsetOf(firstNames);
        }

        // Null when either length, in seconds, is not known.
        public static bool? IsSameLength(int? first, int? second)
        {
            if (!(first > 0) || !(second > 0))
            {
                return null;
            }

            var tolerance = Math.Max(MinimumLengthTolerance, Math.Max(first.Value, second.Value) * LengthTolerance);

            return Math.Abs(first.Value - second.Value) <= tolerance;
        }

        // The files a release would stand in for: those of the recording it names, else those of the main recording.
        // Files of the other recordings say nothing about whether the release is worth having.
        public static List<BookFile> FilesForRelease(IEnumerable<BookFile> files, string releaseTitle)
        {
            var all = files?.ToList() ?? new List<BookFile>();

            if (all.All(x => x == null || CleanName(x.Recording) == null))
            {
                return all;
            }

            var recordings = all.Where(x => x != null).GroupBy(x => CleanName(x.Recording), StringComparer.OrdinalIgnoreCase).ToList();
            var narrator = AudiobookTagText.ParseNarrator(releaseTitle);

            var match = recordings.FirstOrDefault(x => x.Any(f => IsSameNarrator(f.Narrator, narrator) == true)) ??
                        recordings.FirstOrDefault(x => x.Key == null);

            return match?.ToList() ?? all;
        }

        // Why a recording cannot have this name next to the book's other files, or null when it can.
        public static string FindNameProblem(string recording, IEnumerable<BookFile> otherFiles)
        {
            var name = CleanName(recording);
            var others = otherFiles.ToList();

            if (others.Any(x => IsSame(x.Recording, name)))
            {
                return name == null ? "The book already has a main recording" : $"The book already has a recording called '{name}'";
            }

            // The name would not show in its folder, so it would end up in the one of the main recording.
            if (others.Any(x => CleanName(x.Recording) == null && IsInTitle(x.Edition?.Value?.Title, name)))
            {
                return $"'{name}' is part of the book's title already, use another name for this recording";
            }

            return null;
        }

        public static string FormatLength(int? seconds)
        {
            if (!(seconds > 0))
            {
                return null;
            }

            var length = TimeSpan.FromSeconds(seconds.Value);
            var hours = (int)length.TotalHours;

            return hours > 0 ?
                string.Format(CultureInfo.InvariantCulture, "{0} h {1} min", hours, length.Minutes) :
                string.Format(CultureInfo.InvariantCulture, "{0} min", Math.Max(1, length.Minutes));
        }

        private static HashSet<string> NarratorNames(string narrator)
        {
            var cleaned = CleanNarrator(narrator);

            if (cleaned == null)
            {
                return new HashSet<string>();
            }

            return NarratorSeparatorRegex.Split(cleaned)
                .Select(Normalize)
                .Where(x => x.IsNotNullOrWhiteSpace() && !PlaceholderNarrators.Contains(x))
                .ToHashSet();
        }

        private static string Normalize(string value)
        {
            return new string(value.ToLowerInvariant().RemoveAccent().Where(char.IsLetterOrDigit).ToArray());
        }
    }
}
