using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dapper.Tests;

public class SqlBuilderWhereOrderTests
{
    public static IEnumerable<object[]> ClauseOrders()
    {
        foreach (int first in Enumerable.Range(0, 4))
        foreach (int second in Enumerable.Range(0, 4).Where(i => i != first))
        foreach (int third in Enumerable.Range(0, 4).Where(i => i != first && i != second))
        {
            int fourth = 6 - first - second - third;
            yield return new object[] { first, second, third, fourth };
        }
    }

    private static SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        connection.Execute("create table Items(Id integer, TenantId integer, Status integer); insert into Items values (1,1,1),(2,1,2),(3,2,1),(4,2,2),(5,1,3);");
        return connection;
    }

    [Theory]
    [MemberData(nameof(ClauseOrders))]
    public void MixedPredicatesConjoinTheInclusiveGroupRegardlessOfCallOrder(int first, int second, int third, int fourth)
    {
        using var connection = CreateConnection();
        var builder = new SqlBuilder();
        var template = builder.AddTemplate("select Id from Items /**where**/ order by Id");
        foreach (int clause in new[] { first, second, third, fourth })
        {
            switch (clause)
            {
                case 0: builder.Where("TenantId = @tenant", new { tenant = 1 }); break;
                case 1: builder.Where("Id <= @limit", new { limit = 4 }); break;
                case 2: builder.OrWhere("Status = @first", new { first = 1 }); break;
                case 3: builder.OrWhere("Status = @second", new { second = 2 }); break;
            }
        }

        Assert.Equal(new[] { 1, 2 }, connection.Query<int>(template.RawSql, template.Parameters).ToArray());
        Assert.Equal(new[] { "first", "limit", "second", "tenant" }, ((DynamicParameters)template.Parameters).ParameterNames.OrderBy(name => name).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrOnlyPredicatesRemainDisjunctive(bool multiple)
    {
        using var connection = CreateConnection();
        var builder = new SqlBuilder().OrWhere("Status = @first", new { first = 1 });
        if (multiple) builder.OrWhere("Status = @second", new { second = 2 });
        var template = builder.AddTemplate("select Id from Items /**where**/ order by Id");

        Assert.Equal(multiple ? new[] { 1, 2, 3, 4 } : new[] { 1, 3 }, connection.Query<int>(template.RawSql, template.Parameters).ToArray());
    }

    [Fact]
    public void WhereOnlyPredicatesRemainConjunctive()
    {
        using var connection = CreateConnection();
        var builder = new SqlBuilder().Where("TenantId = @tenant", new { tenant = 1 }).Where("Status = @status", new { status = 1 });
        var template = builder.AddTemplate("select Id from Items /**where**/");
        Assert.Equal(new[] { 1 }, connection.Query<int>(template.RawSql, template.Parameters).ToArray());
    }

    [Fact]
    public void AddingWhereAfterResolvingAnOrOnlyTemplateRebuildsBothTemplates()
    {
        using var connection = CreateConnection();
        var builder = new SqlBuilder().OrWhere("Status = @status", new { status = 1 });
        var rows = builder.AddTemplate("select Id from Items /**where**/ order by Id");
        var count = builder.AddTemplate("select count(*) from Items /**where**/");
        Assert.Equal(new[] { 1, 3 }, connection.Query<int>(rows.RawSql, rows.Parameters).ToArray());
        Assert.Equal(2, connection.QuerySingle<int>(count.RawSql, count.Parameters));

        builder.Where("TenantId = @tenant", new { tenant = 1 });

        Assert.Equal(new[] { 1 }, connection.Query<int>(rows.RawSql, rows.Parameters).ToArray());
        Assert.Equal(1, connection.QuerySingle<int>(count.RawSql, count.Parameters));
    }
}
