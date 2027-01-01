using System;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Dapper.Tests;

[Collection("AsyncMultiMapCallbackTests")]
public sealed class AsyncMultiMapCallbackTests : SqliteTypeTestBase
{
    private class NotifyingParameters : SqlMapper.IDynamicParameters, SqlMapper.IParameterCallbacks
    {
        public int CompletedCount { get; private set; }
        void SqlMapper.IDynamicParameters.AddParameters(IDbCommand command, SqlMapper.Identity identity) { }
        void SqlMapper.IParameterCallbacks.OnCompleted() => CompletedCount++;
    }

    private const string Sql = "select 1 as Id, 2 as Id";

    [FactSqlite]
    public void MultiMapNotifiesCustomCallbacks()
    {
        using var connection = GetSQLiteConnection();
        var args = new NotifyingParameters();
        connection.Query<long, long, long>(Sql, (a, b) => a + b, args);
        Assert.Equal(1, args.CompletedCount);
    }

    [Theory] // #2179
    [InlineData(true)]
    [InlineData(false)]
    public async Task MultiMapAsyncNotifiesCustomCallbacks(bool buffered)
    {
        using var connection = GetSQLiteConnection();
        var args = new NotifyingParameters();
        var rows = await connection.QueryAsync<long, long, long>(Sql, (a, b) => a + b, args, buffered: buffered);
        Assert.Equal(3L, rows.Single());
        Assert.Equal(1, args.CompletedCount);
    }

    [Theory] // #2179
    [InlineData(true)]
    [InlineData(false)]
    public async Task MultiMapTypeArrayAsyncNotifiesCustomCallbacks(bool buffered)
    {
        using var connection = GetSQLiteConnection();
        var args = new NotifyingParameters();
        var rows = await connection.QueryAsync(Sql, new[] { typeof(long), typeof(long) },
            o => (long)o[0] + (long)o[1], args, buffered: buffered);
        Assert.Equal(3L, rows.Single());
        Assert.Equal(1, args.CompletedCount);
    }
}
