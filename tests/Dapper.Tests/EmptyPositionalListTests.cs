using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Dapper.Tests;

public sealed partial class MultiMapCachePoisoningTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EmptyPositionalListRetainsItsParameter(bool async, bool dynamicParameters)
    {
        foreach (bool listFirst in new[] { false, true })
        foreach (bool incremental in new[] { false, true })
        {
            bool previous = SqlMapper.Settings.UseIncrementalPseudoPositionalParameterNames;
            try
            {
                SqlMapper.Settings.UseIncrementalPseudoPositionalParameterNames = incremental;
                using var connection = new FakeConnection();
                var sql = listFirst ? "delete from Items where Id in ?ids? and TenantId=?tenant?" : "delete from Items where TenantId=?tenant? and Id in ?ids?";
                var values = new { ids = Array.Empty<int>(), tenant = 42 };
                object parameters = dynamicParameters ? new DynamicParameters(values) : values;
                if (async) await connection.ExecuteAsync(sql, parameters); else connection.Execute(sql, parameters);

                Assert.Equal(2, connection.LastCommandText!.Count(c => c == '?'));
                Assert.Equal(2, connection.LastParameterCount);
                Assert.Equal(listFirst ? new object[] { DBNull.Value, 42 } : new object[] { 42, DBNull.Value }, connection.LastParameterValues);
                Assert.Equal(incremental ? new[] { "1", "2" } : listFirst ? new[] { "ids", "tenant" } : new[] { "tenant", "ids" }, connection.LastParameterNames);
            }
            finally { SqlMapper.Settings.UseIncrementalPseudoPositionalParameterNames = previous; }
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 2)]
    [InlineData(2, 0)]
    [InlineData(2, 2)]
    public void MultiplePositionalListsPreserveParameterOrder(int firstCount, int secondCount)
    {
        using var connection = new FakeConnection();
        var first = Enumerable.Range(1, firstCount).ToArray();
        var second = Enumerable.Range(10, secondCount).ToArray();
        connection.Execute("delete from Items where Id in ?first? and OtherId in ?second? and TenantId=?tenant?", new { second, tenant = 42, first });
        var expected = (firstCount == 0 ? new object[] { DBNull.Value } : first.Cast<object>())
            .Concat(secondCount == 0 ? new object[] { DBNull.Value } : second.Cast<object>()).Concat(new object[] { 42 }).ToArray();
        Assert.Equal(expected, connection.LastParameterValues);
        Assert.Equal(expected.Length, connection.LastCommandText!.Count(c => c == '?'));
    }

    [Fact]
    public void SoleEmptyPositionalListIsRewrittenAndBound()
    {
        using var connection = new FakeConnection();
        connection.Execute("delete from Items where Id in ?ids?", new { ids = Array.Empty<int>() });
        Assert.Equal("delete from Items where Id in (SELECT ? WHERE 1 = 0)", connection.LastCommandText);
        Assert.Equal(new object[] { DBNull.Value }, connection.LastParameterValues);
    }

    [Fact]
    public void EmptyNamedListStillUsesItsNamedDummyParameter()
    {
        using var connection = new FakeConnection();
        connection.Execute("delete from Items where Id in @ids and TenantId=@tenant", new { ids = Array.Empty<int>(), tenant = 42 });
        Assert.Equal("delete from Items where Id in (SELECT @ids WHERE 1 = 0) and TenantId=@tenant", connection.LastCommandText);
        Assert.Equal(2, connection.LastParameterCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedPositionalListReferencesRemainUnsupported(bool empty)
    {
        using var connection = new FakeConnection();
        var error = Assert.Throws<InvalidOperationException>(() => connection.Execute(
            "delete from Items where Id in ?ids? or OtherId in ?ids?", new { ids = empty ? Array.Empty<int>() : new[] { 1 } }));
        Assert.Equal("When passing parameters by position, each parameter can only be referenced once", error.Message);
    }
}
