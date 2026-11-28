namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.SpecFuzzer;

/// <summary>
/// Result of spec generation: the specification and a human-readable description
/// for diagnostic output on test failure.
/// </summary>
internal sealed record FuzzedSpec(
    Specification<int, TestProduct> Spec,
    string Description);

/// <summary>
/// Generates random <see cref="Specification{TId,TAggregate}"/> instances for fuzz testing.
/// All randomness is deterministic via <see cref="DeterministicRandom"/> (K.2.1).
///
/// <b>Predicate types (15):</b>
/// String equality (Category), string containment (Name.Contains),
/// numeric comparison (Price/Stock: GT, LT, range, equality),
/// null checks (Discount/Priority: is-null, is-not-null),
/// nullable value comparison (Discount GT, Priority equality),
/// key equality (Id).
///
/// <b>Composition:</b> single (40%), And (25%), Or (25%), nested And+Or (10%).
/// <b>Ordering:</b> none (1/7), asc/desc on Name/Price/Stock (6/7).
/// <b>Pagination:</b> none, Skip, Take, Skip+Take (only when ordered).
///
/// Cross-provider ready: generates <see cref="ISpecification{TId,TAggregate}"/>
/// instances evaluable by EF, Mongo, and Dapper providers.
/// </summary>
internal sealed class SpecificationGenerator
{
    private readonly DeterministicRandom _rng;
    private readonly IReadOnlyList<TestProduct> _seedData;
    private readonly IReadOnlyList<string> _categories;
    private readonly IReadOnlyList<decimal> _prices;
    private readonly IReadOnlyList<int> _stocks;
    private readonly IReadOnlyList<decimal> _nonNullDiscounts;
    private readonly IReadOnlyList<int> _nonNullPriorities;

    public SpecificationGenerator(DeterministicRandom rng, IReadOnlyList<TestProduct> seedData)
    {
        _rng = rng;
        _seedData = seedData;
        _categories = seedData.Select(p => p.Category).Distinct().ToArray();
        _prices = seedData.Select(p => p.Price).Distinct().OrderBy(x => x).ToArray();
        _stocks = seedData.Select(p => p.StockQuantity).Distinct().OrderBy(x => x).ToArray();
        _nonNullDiscounts = seedData
            .Where(p => p.Discount.HasValue)
            .Select(p => p.Discount!.Value).Distinct().OrderBy(x => x).ToArray();
        _nonNullPriorities = seedData
            .Where(p => p.Priority.HasValue)
            .Select(p => p.Priority!.Value).Distinct().OrderBy(x => x).ToArray();
    }

    /// <summary>Generates one random specification with criteria, ordering, and pagination.</summary>
    public FuzzedSpec Generate()
    {
        var (spec, desc) = GenerateComposedSpec();
        var hasOrdering = ApplyRandomOrdering(spec, ref desc);
        if (hasOrdering)
            ApplyRandomPagination(spec, ref desc);
        return new FuzzedSpec(spec, desc);
    }

    // ── Composition ──────────────────────────────────────────────────────

    private (Specification<int, TestProduct> Spec, string Desc) GenerateComposedSpec()
    {
        var roll = _rng.Next(100);

        if (roll < 40) // 40%: single predicate
        {
            var (expr, desc) = GenerateLeafPredicate();
            return (new Specification<int, TestProduct>(expr), desc);
        }

        if (roll < 65) // 25%: And
        {
            var (exprA, descA) = GenerateLeafPredicate();
            var (exprB, descB) = GenerateLeafPredicate();
            var specA = new Specification<int, TestProduct>(exprA);
            var specB = new Specification<int, TestProduct>(exprB);
            return (specA.And(specB), $"({descA}) AND ({descB})");
        }

        if (roll < 90) // 25%: Or
        {
            var (exprA, descA) = GenerateLeafPredicate();
            var (exprB, descB) = GenerateLeafPredicate();
            var specA = new Specification<int, TestProduct>(exprA);
            var specB = new Specification<int, TestProduct>(exprB);
            return (specA.Or(specB), $"({descA}) OR ({descB})");
        }

        // 10%: nested (And+Or or Or+And)
        {
            var (exprA, descA) = GenerateLeafPredicate();
            var (exprB, descB) = GenerateLeafPredicate();
            var (exprC, descC) = GenerateLeafPredicate();
            var specA = new Specification<int, TestProduct>(exprA);
            var specB = new Specification<int, TestProduct>(exprB);
            var specC = new Specification<int, TestProduct>(exprC);

            if (_rng.NextBool())
            {
                // And(Or(a, b), c)
                var inner = specA.Or(specB);
                return (inner.And(specC), $"(({descA}) OR ({descB})) AND ({descC})");
            }

            // Or(And(a, b), c)
            var innerAnd = specA.And(specB);
            return (innerAnd.Or(specC), $"(({descA}) AND ({descB})) OR ({descC})");
        }
    }

    // ── Ordering ─────────────────────────────────────────────────────────

    private bool ApplyRandomOrdering(Specification<int, TestProduct> spec, ref string desc)
    {
        var roll = _rng.Next(7);
        switch (roll)
        {
            case 1: spec.ApplyOrder(p => p.Name);                  desc += " | ORDER BY Name";       return true;
            case 2: spec.ApplyOrder(p => p.Price);                 desc += " | ORDER BY Price";      return true;
            case 3: spec.ApplyOrder(p => p.StockQuantity);         desc += " | ORDER BY Stock";      return true;
            case 4: spec.ApplyOrderDescending(p => p.Name);        desc += " | ORDER BY Name DESC";  return true;
            case 5: spec.ApplyOrderDescending(p => p.Price);       desc += " | ORDER BY Price DESC"; return true;
            case 6: spec.ApplyOrderDescending(p => p.StockQuantity); desc += " | ORDER BY Stock DESC"; return true;
            default: return false;
        }
    }

    // ── Pagination ───────────────────────────────────────────────────────

    private void ApplyRandomPagination(Specification<int, TestProduct> spec, ref string desc)
    {
        var count = _seedData.Count;
        switch (_rng.Next(4))
        {
            case 1: // Skip only (take all remaining)
                var skip = _rng.Next(1, count / 2);
                spec.ApplyPaging(skip, count);
                desc += $" | SKIP {skip}";
                break;
            case 2: // Take only
                var take = _rng.Next(1, count / 2);
                spec.ApplyPaging(0, take);
                desc += $" | TAKE {take}";
                break;
            case 3: // Skip + Take
                var s = _rng.Next(1, count / 3);
                var t = _rng.Next(1, count / 3);
                spec.ApplyPaging(s, t);
                desc += $" | SKIP {s} TAKE {t}";
                break;
            // 0: no pagination
        }
    }

    // ── Leaf predicate generators (15 types) ─────────────────────────────

    private (Expression<Func<TestProduct, bool>> Expr, string Desc) GenerateLeafPredicate()
    {
        return _rng.Next(15) switch
        {
            0  => CategoryEquals(),
            1  => NameContains(),
            2  => PriceGreaterThan(),
            3  => PriceLessThan(),
            4  => PriceRange(),
            5  => StockGreaterThan(),
            6  => StockLessThan(),
            7  => StockEquals(),
            8  => DiscountIsNull(),
            9  => DiscountIsNotNull(),
            10 => DiscountGreaterThan(),
            11 => PriorityIsNull(),
            12 => PriorityIsNotNull(),
            13 => PriorityEquals(),
            14 => IdEquals(),
            _  => CategoryEquals()
        };
    }

    // ── String predicates ────────────────────────────────────────────────

    private (Expression<Func<TestProduct, bool>>, string) CategoryEquals()
    {
        var value = _rng.Pick(_categories);
        return (p => p.Category == value, $"Category == \"{value}\"");
    }

    private (Expression<Func<TestProduct, bool>>, string) NameContains()
    {
        var product = _rng.Pick(_seedData);
        var name = product.Name;
        // Extract a substring of length 2..8 from a random position.
        // Uses values from actual seed data to ensure case-consistency
        // between C# String.Contains (case-sensitive) and SQL LIKE
        // (case-insensitive with default collation).
        var maxStart = Math.Max(1, name.Length - 2);
        var start = _rng.Next(maxStart);
        var remaining = name.Length - start;
        var length = _rng.Next(2, Math.Min(remaining + 1, 9));
        var substring = name.Substring(start, length);
        return (p => p.Name.Contains(substring), $"Name.Contains(\"{substring}\")");
    }

    // ── Numeric predicates (Price) ───────────────────────────────────────

    private (Expression<Func<TestProduct, bool>>, string) PriceGreaterThan()
    {
        var value = _rng.Pick(_prices);
        return (p => p.Price > value, $"Price > {value}");
    }

    private (Expression<Func<TestProduct, bool>>, string) PriceLessThan()
    {
        var value = _rng.Pick(_prices);
        return (p => p.Price < value, $"Price < {value}");
    }

    private (Expression<Func<TestProduct, bool>>, string) PriceRange()
    {
        var a = _rng.Pick(_prices);
        var b = _rng.Pick(_prices);
        var min = Math.Min(a, b);
        var max = Math.Max(a, b);
        return (p => p.Price >= min && p.Price <= max, $"Price in [{min}, {max}]");
    }

    // ── Numeric predicates (StockQuantity) ───────────────────────────────

    private (Expression<Func<TestProduct, bool>>, string) StockGreaterThan()
    {
        var value = _rng.Pick(_stocks);
        return (p => p.StockQuantity > value, $"Stock > {value}");
    }

    private (Expression<Func<TestProduct, bool>>, string) StockLessThan()
    {
        var value = _rng.Pick(_stocks);
        return (p => p.StockQuantity < value, $"Stock < {value}");
    }

    private (Expression<Func<TestProduct, bool>>, string) StockEquals()
    {
        var value = _rng.Pick(_stocks);
        return (p => p.StockQuantity == value, $"Stock == {value}");
    }

    // ── Nullable predicates (Discount: decimal?) ─────────────────────────

    private (Expression<Func<TestProduct, bool>>, string) DiscountIsNull()
        => (p => p.Discount == null, "Discount IS NULL");

    private (Expression<Func<TestProduct, bool>>, string) DiscountIsNotNull()
        => (p => p.Discount != null, "Discount IS NOT NULL");

    private (Expression<Func<TestProduct, bool>>, string) DiscountGreaterThan()
    {
        if (_nonNullDiscounts.Count == 0) return DiscountIsNotNull();
        var value = _rng.Pick(_nonNullDiscounts);
        return (p => p.Discount > value, $"Discount > {value}");
    }

    // ── Nullable predicates (Priority: int?) ─────────────────────────────

    private (Expression<Func<TestProduct, bool>>, string) PriorityIsNull()
        => (p => p.Priority == null, "Priority IS NULL");

    private (Expression<Func<TestProduct, bool>>, string) PriorityIsNotNull()
        => (p => p.Priority != null, "Priority IS NOT NULL");

    private (Expression<Func<TestProduct, bool>>, string) PriorityEquals()
    {
        if (_nonNullPriorities.Count == 0) return PriorityIsNull();
        var value = _rng.Pick(_nonNullPriorities);
        return (p => p.Priority == value, $"Priority == {value}");
    }

    // ── Key predicate ────────────────────────────────────────────────────

    private (Expression<Func<TestProduct, bool>>, string) IdEquals()
    {
        var product = _rng.Pick(_seedData);
        var id = product.Id;
        return (p => p.Id == id, $"Id == {id}");
    }

    // ── Seed data generation ─────────────────────────────────────────────

    private static readonly string[] Categories =
        ["Electronics", "Clothing", "Books", "Food", "Tools"];

    /// <summary>
    /// Generates a deterministic set of <see cref="TestProduct"/> instances for fuzzing.
    /// Uses the provided <see cref="DeterministicRandom"/> for all randomness (K.2.1).
    /// Products have diverse values across all field types (string, decimal, int,
    /// nullable decimal, nullable int) to maximize predicate coverage.
    /// </summary>
    public static IReadOnlyList<TestProduct> GenerateSeedData(DeterministicRandom rng, int count = 50)
    {
        // Ordering ties are undefined by contract: ISpecification has a single order key
        // (no secondary key), so providers may return tied rows in any order. Price and
        // Stock are the generated order keys that could tie, so they are drawn unique
        // (redrawn on collision, still from the seeded rng) to keep ordered comparisons
        // deterministic. Name is unique by construction.
        var products = new List<TestProduct>(count);
        var usedPrices = new HashSet<decimal>();
        var usedStocks = new HashSet<int>();
        for (var i = 0; i < count; i++)
        {
            var id = i + 1;
            var name = $"Product-{id:D3}";
            decimal price;
            do { price = Math.Round((decimal)(rng.NextDouble() * 499 + 1), 2); }
            while (!usedPrices.Add(price));
            var category = Categories[rng.Next(Categories.Length)];
            int stock;
            do { stock = rng.Next(0, 1001); }
            while (!usedStocks.Add(stock));

            // ~40% null discounts, ~60% with value in [0.50, 50.00]
            decimal? discount = rng.Next(100) < 40
                ? null
                : Math.Round(rng.NextDecimal(0.50m, 50.00m), 2);

            // ~50% null priorities, ~50% with value in [1, 10]
            int? priority = rng.Next(100) < 50
                ? null
                : rng.Next(1, 11);

            products.Add(new TestProduct(id, name, price, category, stock, discount, priority));
        }

        return products;
    }
}
