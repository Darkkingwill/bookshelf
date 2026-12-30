using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Recording: the name of an additional recording of the same book. NULL is the book's main recording.
    // Narrator: who reads the file. NULL is "not looked at yet", an empty string is "nobody is named".
    [Migration(045)]
    public class add_book_file_recording : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("BookFiles").AddColumn("Recording").AsString().Nullable();
            Alter.Table("BookFiles").AddColumn("Narrator").AsString().Nullable();
        }
    }
}
