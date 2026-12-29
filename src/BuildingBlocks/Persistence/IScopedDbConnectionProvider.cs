using System.Data.Common;

namespace GhaylStack.Framework.Persistence;

public interface IScopedDbConnectionProvider
{
    DbConnection GetConnection(string dbProvider, string connectionString);
}
