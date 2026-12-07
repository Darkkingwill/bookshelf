using System;
using System.Linq;
using NLog;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Indexers
{
    public class KeepIndexerSessionsAliveService : IExecute<KeepIndexerSessionsAliveCommand>
    {
        private readonly IIndexerFactory _indexerFactory;
        private readonly Logger _logger;

        public KeepIndexerSessionsAliveService(IIndexerFactory indexerFactory, Logger logger)
        {
            _indexerFactory = indexerFactory;
            _logger = logger;
        }

        public void Execute(KeepIndexerSessionsAliveCommand message)
        {
            foreach (var indexer in _indexerFactory.GetAvailableProviders().Where(i => i is IKeepSessionAlive))
            {
                try
                {
                    ((IKeepSessionAlive)indexer).KeepSessionAlive();
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Couldn't check the session of indexer {0}", indexer.Definition.Name);
                }
            }
        }
    }
}
