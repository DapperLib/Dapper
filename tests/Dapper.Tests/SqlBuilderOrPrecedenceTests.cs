using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dapper.Tests
{
    public class SqlBuilderOrPrecedenceTests
    {
        private const string Salaries =
            "(select 1 as person_id, 1 as month union all select 1, 2 union all select 1, 3 union all select 2, 1 union all select 2, 2)";

        [Fact]
        public void WhereWithOr_DoesNotReturnOtherRows()
        {
            var builder = new SqlBuilder()
                .Where("person_id = @person", new { person = 1 })
                .Where("month = @m1 OR month = @m2", new { m1 = 1, m2 = 2 });

            AssertRows(builder, $"select person_id * 10 + month from {Salaries} /**where**/ order by 1", 11, 12);
        }

        [Fact]
        public void HavingWithOr_DoesNotReturnOtherRows()
        {
            var builder = new SqlBuilder()
                .Having("person_id = @person", new { person = 1 })
                .Having("sum(month) = @s1 OR sum(month) = @s2", new { s1 = 6, s2 = 3 });

            AssertRows(builder, $"select person_id from {Salaries} group by person_id /**having**/ order by 1", 1);
        }

        [Fact]
        public void WhereWithOr_ThenOrWhere_DoesNotReturnOtherRows()
        {
            var builder = new SqlBuilder()
                .Where("person_id = @p1 OR person_id = @p2", new { p1 = 1, p2 = 2 })
                .OrWhere("month = @month", new { month = 3 });

            AssertRows(builder, $"select person_id * 10 + month from {Salaries} /**where**/ order by 1", 13);
        }

        [Theory]
        [InlineData("a = 1 or b = 2", "c = 3", "WHERE (a = 1 or b = 2\n) AND c = 3\n")]
        [InlineData("a = 1\nOR\nb = 2", "c = 3", "WHERE (a = 1\nOR\nb = 2\n) AND c = 3\n")]
        [InlineData("a = 1 OR b = 2 -- note", "c = 3", "WHERE (a = 1 OR b = 2 -- note\n) AND c = 3\n")]
        [InlineData("a = 1", "b = 2", "WHERE a = 1 AND b = 2\n")]
        [InlineData("Color = @c", "order_id = @o", "WHERE Color = @c AND order_id = @o\n")]
        [InlineData("a = 1 OR b = 2", null, "WHERE a = 1 OR b = 2\n")]
        public void Where_OnlyBracketsOrNextToOtherClauses(string first, string? second, string expected)
        {
            var builder = new SqlBuilder().Where(first);
            if (second is not null) builder.Where(second);

            Assert.Equal(expected, builder.AddTemplate("/**where**/").RawSql);
        }

        [Fact]
        public void OtherClausesWithOr_AreUnchanged()
        {
            var template = new SqlBuilder()
                .Select("a OR b AS c").Select("d")
                .Set("a = b OR c").Set("d = 1")
                .OrderBy("a OR b").OrderBy("d")
                .AddTemplate("/**select**/|/**set**/|/**orderby**/");

            Assert.Equal("a OR b AS c , d\n|SET a = b OR c , d = 1\n|ORDER BY a OR b , d\n", template.RawSql);
        }

        private static void AssertRows(SqlBuilder builder, string sql, params int[] expected)
        {
            using var connection = new SqliteConnection("Data Source=:memory:");
            var template = builder.AddTemplate(sql);
            Assert.Equal(expected, connection.Query<int>(template.RawSql, template.Parameters).ToArray());
        }
    }
}
