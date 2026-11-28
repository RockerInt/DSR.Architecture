namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Tests.Infrastructure;

/// <summary>
/// Concrete MongoDbContext used exclusively in tests.
/// Accepts connection string and database name directly (no IOptions dependency).
/// </summary>
internal sealed class TestMongoDbContext : MongoDbContext
{
    public TestMongoDbContext(string connectionString, string databaseName)
        : base(options =>
        {
            options.ConnectionString = connectionString;
            options.Database = databaseName;
        })
    {
    }
}
