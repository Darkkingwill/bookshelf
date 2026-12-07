namespace NzbDrone.Core.Indexers
{
    // An indexer whose login lapses when it isn't used for a while.
    public interface IKeepSessionAlive
    {
        void KeepSessionAlive();
    }
}
