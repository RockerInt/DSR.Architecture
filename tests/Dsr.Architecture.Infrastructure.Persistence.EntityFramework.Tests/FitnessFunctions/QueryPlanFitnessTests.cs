using System.Reflection;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.CompiledQueries;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Evaluators;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Observability;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.QueryPlan;
using Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.FitnessFunctions;

/// <summary>
/// V14.4.3 Fitness Functions: QueryPlan, fingerprint versioning, and validation infrastructure.
/// </summary>
[Trait("Category", "FitnessFunction")]
public class QueryPlanFitnessTests
{
    // ──────────────────────────────────────────────────────────────────────
    // FF-063: FingerprintVersion must be included in QueryShapeKey
    // Guards cache key correctness when fingerprint algorithm changes.
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-063: FingerprintVersion included in QueryShapeKey")]
    public void FF_063_FingerprintVersion_Included_In_QueryShapeKey()
    {
        var shapeKeyProps = typeof(QueryShapeKey).GetProperties();
        Assert.Contains(shapeKeyProps, p => p.Name == "FingerprintVersion");

        // Verify two keys with different versions are NOT equal
        var shape = new QueryShape
        {
            HasCriteria = true,
            IncludeCount = 0,
            HasOrderBy = false,
            HasPaging = false,
            HasGroupBy = false,
            AggregationCount = 0,
            HasProjection = false,
            ExpressionFingerprint = 12345L
        };

        var key1 = new QueryShapeKey
        {
            AggregateType = typeof(object),
            SpecificationType = typeof(object),
            Kind = QueryKind.List,
            TrackingEnabled = true,
            Shape = shape,
            FingerprintVersion = 1
        };

        var key2 = new QueryShapeKey
        {
            AggregateType = typeof(object),
            SpecificationType = typeof(object),
            Kind = QueryKind.List,
            TrackingEnabled = true,
            Shape = shape,
            FingerprintVersion = 2
        };

        Assert.NotEqual(key1, key2);
        Assert.NotEqual(key1.GetHashCode(), key2.GetHashCode());
    }

    [Fact(DisplayName = "FF-063b: ExpressionFingerprintVisitor declares FingerprintVersion constant")]
    public void FF_063b_FingerprintVisitor_Has_Version_Constant()
    {
        var field = typeof(ExpressionFingerprintVisitor)
            .GetField("FingerprintVersion", BindingFlags.Public | BindingFlags.Static);

        Assert.NotNull(field);
        Assert.True(field.IsLiteral, "FingerprintVersion must be a const");
        Assert.IsType<int>(field.GetRawConstantValue());
        Assert.True((int)field.GetRawConstantValue()! >= 1,
            "FingerprintVersion must be >= 1");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-064: Legacy evaluator registered as keyed service when validation enabled
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-064: Legacy evaluator registered as keyed service")]
    public void FF_064_Legacy_Evaluator_Registered_As_Keyed_Service()
    {
        var services = new ServiceCollection();
        services.AddCompiledQueriesPersistence();

        // Verify the keyed service descriptor exists in the collection
        var legacyDescriptor = services.FirstOrDefault(d =>
            d.IsKeyedService
            && d.ServiceType == typeof(ISpecificationEvaluator)
            && d.ServiceKey is string key
            && key == "dsr.persistence.legacy");

        Assert.NotNull(legacyDescriptor);
        Assert.Equal(ServiceLifetime.Scoped, legacyDescriptor.Lifetime);
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-065: QueryPlan stores OriginatingSpecification and SpecificationType
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-065: QueryPlan has OriginatingSpecification and SpecificationType fields")]
    public void FF_065_QueryPlan_Has_Specification_Fields()
    {
        var props = typeof(QueryPlan.QueryPlan).GetProperties(BindingFlags.Public | BindingFlags.Instance);

        Assert.Contains(props, p => p.Name == "OriginatingSpecification" && p.PropertyType == typeof(object));
        Assert.Contains(props, p => p.Name == "SpecificationType" && p.PropertyType == typeof(Type));
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-066: QueryPlan identity is based on CacheKey only
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-066: QueryPlan equality uses CacheKey only")]
    public void FF_066_QueryPlan_Equality_Uses_CacheKey_Only()
    {
        var shape = new QueryShape
        {
            HasCriteria = true,
            IncludeCount = 0,
            HasOrderBy = false,
            HasPaging = false,
            HasGroupBy = false,
            AggregationCount = 0,
            HasProjection = false,
            ExpressionFingerprint = 999L
        };

        var key = new QueryShapeKey
        {
            AggregateType = typeof(object),
            SpecificationType = typeof(object),
            Kind = QueryKind.List,
            TrackingEnabled = true,
            Shape = shape,
            FingerprintVersion = 1
        };

        var plan1 = new QueryPlan.QueryPlan
        {
            CacheKey = key,
            Kind = QueryKind.List,
            Strategy = ExecutionStrategy.Compiled,
            Materialization = MaterializationStrategy.Buffered,
            Shape = shape,
            StrategyReason = "test",
            OriginatingSpecification = "spec1",
            SpecificationType = typeof(string)
        };

        var plan2 = new QueryPlan.QueryPlan
        {
            CacheKey = key,
            Kind = QueryKind.List,
            Strategy = ExecutionStrategy.Dynamic,  // Different strategy
            Materialization = MaterializationStrategy.Buffered,
            Shape = shape,
            StrategyReason = "different",
            OriginatingSpecification = "spec2",    // Different spec
            SpecificationType = typeof(int)        // Different type
        };

        // Same CacheKey → equal
        Assert.Equal(plan1, plan2);
        Assert.Equal(plan1.GetHashCode(), plan2.GetHashCode());
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-067: IResultComparer<T> has correct constraints
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-067: IResultComparer<T> has 'where T : class' and contravariant T")]
    public void FF_067_IResultComparer_Has_Correct_Constraints()
    {
        var type = typeof(IResultComparer<>);
        var genericParam = type.GetGenericArguments()[0];

        // T must have class constraint
        Assert.True(genericParam.GenericParameterAttributes.HasFlag(
            System.Reflection.GenericParameterAttributes.ReferenceTypeConstraint),
            "IResultComparer<T> must have 'where T : class'");

        // T must be contravariant (in)
        Assert.True(genericParam.GenericParameterAttributes.HasFlag(
            System.Reflection.GenericParameterAttributes.Contravariant),
            "IResultComparer<T> must have 'in T' variance");
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-068: ComparisonResult has no naming collision
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-068: ComparisonResult is a single type with factory methods")]
    public void FF_068_ComparisonResult_No_Naming_Collision()
    {
        // Verify ComparisonResult is a record with IsEqual property
        var type = typeof(ComparisonResult);
        Assert.True(type.IsClass, "ComparisonResult must be a class (record)");
        Assert.True(type.IsSealed, "ComparisonResult must be sealed");

        var isEqual = type.GetProperty("IsEqual");
        Assert.NotNull(isEqual);

        // Verify factory methods exist on the same type
        var equalField = type.GetField("Equal", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(equalField);

        var notEqualMethod = type.GetMethod("NotEqual", new[] { typeof(string[]) });
        Assert.NotNull(notEqualMethod);
    }

    // ──────────────────────────────────────────────────────────────────────
    // FF-069: PersistenceFeatureFlags includes validation flags
    // ──────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FF-069: PersistenceFeatureFlags has EnableValidationMode and FailOnValidationMismatch")]
    public void FF_069_FeatureFlags_Have_Validation_Properties()
    {
        var props = typeof(PersistenceFeatureFlags)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance);

        Assert.Contains(props, p => p.Name == "EnableValidationMode" && p.PropertyType == typeof(bool));
        Assert.Contains(props, p => p.Name == "FailOnValidationMismatch" && p.PropertyType == typeof(bool));

        // Defaults must be safe
        var flags = new PersistenceFeatureFlags();
        Assert.False(flags.EnableValidationMode, "EnableValidationMode must default to false");
        Assert.True(flags.FailOnValidationMismatch, "FailOnValidationMismatch must default to true");
    }
}
