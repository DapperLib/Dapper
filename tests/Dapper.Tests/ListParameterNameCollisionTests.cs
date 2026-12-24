using System.Linq;
using Xunit;
using FakeConnection = Dapper.Tests.MultiMapCachePoisoningTests.FakeConnection;

namespace Dapper.Tests
{
    // expanding @p1 generates @p11, @p12, etc; these must not clash with other parameters in the query
    [Collection(NonParallelDefinition.Name)]
    public sealed class ListParameterNameCollisionTests : SqliteTypeTestBase
    {
        private static void AssertExecuted(string sql, object args, string expectedSql, string[] expectedNames, object[] expectedValues)
        {
            using var conn = new FakeConnection();
            conn.Execute(sql, args);
            Assert.Equal(expectedSql, conn.LastCommandText);
            Assert.Equal(expectedNames, conn.LastParameterNames);
            Assert.Equal(expectedValues, conn.LastParameterValues);
        }

        [FactSqlite]
        public void Issue898_CollidingLists_ReturnExpectedRows()
        {
            using var connection = GetSQLiteConnection();
            var result = connection.Query<int>(
                "select Id from (select 1 as Id union all select 2 union all select 3 union all select 4 union all select 5) v where Id in @p1 or Id in @p11 order by Id",
                new { p1 = new[] { 1, 2 }, p11 = new[] { 3, 4 } }).ToList();
            Assert.Equal(new[] { 1, 2, 3, 4 }, result);
        }

        [Fact]
        public void Issue898_ListAndList() => AssertExecuted(
            "select 1 where A in @p1 or B in @P11",
            new { p1 = new[] { 1, 2 }, P11 = new[] { 3, 4 } },
            "select 1 where A in (@p1_1,@p1_2) or B in (@P111,@P112)",
            new[] { "p1_1", "p1_2", "P111", "P112" },
            new object[] { 1, 2, 3, 4 });

        [FactSqlite]
        public void Issue898_ListAndScalar()
        {
            using var connection = GetSQLiteConnection();
            var result = connection.Query<int>(
                "select Id from (select 1 as Id union all select 2 union all select 3 union all select 99) v where Id in @p1 or Id = @p11 order by Id",
                new { p1 = new[] { 1, 2 }, p11 = 99 }).ToList();
            Assert.Equal(new[] { 1, 2, 99 }, result);
        }

        [FactSqlite]
        public void Issue898_DynamicParameters_LongListAfterCollidingList()
        {
            // the 11th item of @p1 would otherwise be @p111, which is also the first item of @p11
            var args = new DynamicParameters();
            args.Add("p11", new[] { 100, 101 });
            args.Add("p1", Enumerable.Range(1, 11));

            using var connection = GetSQLiteConnection();
            var result = connection.Query<int>(
                "select Id from (select 1 as Id union all select 11 union all select 12 union all select 100 union all select 101) v where Id in @p1 or Id in @p11 order by Id",
                args).ToList();
            Assert.Equal(new[] { 1, 11, 100, 101 }, result);
        }

        [Fact]
        public void Issue898_SeparatedNameAlsoInUse() => AssertExecuted(
            "select 1 where C = @p1_1 or A in @p1 or B = @p11",
            new { p1 = new[] { 1, 2 }, p11 = 3, p1_1 = 4 },
            "select 1 where C = @p1_1 or A in (@p1__1,@p1__2) or B = @p11",
            new[] { "p1__1", "p1__2", "p11", "p1_1" },
            new object[] { 1, 2, 3, 4 });

        [Fact]
        public void Issue898_OptimizeForUnknownHint() => AssertExecuted(
            "select 1 where A in @p1 or B = @p11 option (optimize for (@p1 unknown, @p11 unknown))",
            new { p1 = new[] { 1, 2 }, p11 = 3 },
            "select 1 where A in (@p1_1,@p1_2) or B = @p11 option (optimize for (@p1_1 unknown,@p1_2 unknown, @p11 unknown))",
            new[] { "p1_1", "p1_2", "p11" },
            new object[] { 1, 2, 3 });

        [Fact]
        public void Issue898_PseudoPositional()
        {
            using var conn = new FakeConnection();
            conn.Execute("select 1 where A in ?p1? or B in ?p11?", new { p1 = new[] { 1, 2 }, p11 = new[] { 3, 4 } });
            Assert.Equal("select 1 where A in (?,?) or B in (?,?)", conn.LastCommandText);
            Assert.Equal(new object[] { 1, 2, 3, 4 }, conn.LastParameterValues);
        }

        [Fact]
        public void Issue898_PaddedList()
        {
            bool oldVal = SqlMapper.Settings.PadListExpansions;
            try
            {
                SqlMapper.Settings.PadListExpansions = true;
                using var conn = new FakeConnection();
                // 6 items are padded to 10, which would otherwise reach @p110
                conn.Execute("select 1 where A in @p1 or B = @p110", new { p1 = Enumerable.Range(1, 6), p110 = 99 });
                Assert.Equal(
                    Enumerable.Range(1, 10).Select(i => "p1_" + i).Concat(new[] { "p110" }),
                    conn.LastParameterNames);
            }
            finally
            {
                SqlMapper.Settings.PadListExpansions = oldVal;
            }
        }

        [Fact]
        public void Issue898_NonCollidingNamesAreUnchanged() => AssertExecuted(
            "select 1 where A in @p1 or B in @p2 or C = @p1b",
            new { p1 = new[] { 1, 2 }, p2 = new[] { 3, 4 }, p1b = 5 },
            "select 1 where A in (@p11,@p12) or B in (@p21,@p22) or C = @p1b",
            new[] { "p11", "p12", "p21", "p22", "p1b" },
            new object[] { 1, 2, 3, 4, 5 });
    }
}
