using Dsr.Architecture.Domain.Aggregates;
using Dsr.Architecture.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Bson.Serialization.Serializers;

namespace Dsr.Architecture.Infrastructure.Persistence.Mongo.Core;

/// <summary>
/// Provides one-time, thread-safe BSON serialization configuration for MongoDB.
/// This class ensures that conventions and serializers are registered only once per application lifetime.
/// </summary>
public static class MongoDbConfigurator
{
    private static bool _isConfigured;
    private static readonly object Lock = new();

    /// <summary>
    /// Ensures BSON serialization is configured exactly once.
    /// Uses double-checked locking for thread safety.
    /// </summary>
    public static void EnsureConfigured()
    {
        if (_isConfigured)
            return;

        lock (Lock)
        {
            if (_isConfigured)
                return;

            Configure();
            _isConfigured = true;
        }
    }

    /// <summary>
    /// Configures BSON serialization conventions and serializers.
    /// This method should only be called once during application startup.
    /// </summary>
    private static void Configure()
    {
        // Register camelCase naming convention
        var conventionPack = new ConventionPack
        {
            new CamelCaseElementNameConvention()
        };
        ConventionRegistry.Register("camelCase", conventionPack, _ => true);

        // Register ObjectId serializer as string representation
        BsonSerializer.RegisterSerializer(new ObjectIdSerializer(BsonType.String));

        // BUG-BSON-01: The domain entity hierarchy (Entity → Entity<TId> → AggregateRoot<TId>)
        // uses C# 'new' to shadow the 'Id' and 'Version' properties at each level.
        // The BSON driver maps every class in the chain independently, causing duplicate
        // element-name conflicts (_id for Id, version for Version).
        //
        // Fix: Register explicit class maps for the non-authoritative base classes to
        // unmap the conflicting properties. The authoritative mappings live on
        // MongoEntity<TId> where [BsonId] and [BsonElement] attributes are declared.
        RegisterBaseClassMaps();
    }

    private static void RegisterBaseClassMaps()
    {
        // Entity (non-generic): unmap dynamic Id so it doesn't conflict with MongoEntity<TId>.Id.
        // CamelCase + "Id" naming convention both map this to _id; the authoritative mapping
        // is declared on MongoEntity<TId> via [BsonId].
        if (!BsonClassMap.IsClassMapRegistered(typeof(Entity)))
        {
            BsonClassMap.RegisterClassMap<Entity>(cm =>
            {
                cm.AutoMap();
                cm.UnmapProperty(e => e.Id);
            });
        }

        // Entity<ObjectId>: same issue — shadows Entity.Id with a TId-typed property that
        // the driver also tries to map to _id.
        if (!BsonClassMap.IsClassMapRegistered(typeof(Entity<ObjectId>)))
        {
            BsonClassMap.RegisterClassMap<Entity<ObjectId>>(cm =>
            {
                cm.AutoMap();
                cm.UnmapProperty(e => e.Id);
            });
        }

        // AggregateRoot<ObjectId>: has a 'Version' property that maps to 'version'.
        // MongoEntity<ObjectId> shadows it with [BsonElement("version")] — unmap the base one.
        if (!BsonClassMap.IsClassMapRegistered(typeof(AggregateRoot<ObjectId>)))
        {
            BsonClassMap.RegisterClassMap<AggregateRoot<ObjectId>>(cm =>
            {
                cm.AutoMap();
                cm.UnmapProperty(e => e.Version);
            });
        }
    }
}
