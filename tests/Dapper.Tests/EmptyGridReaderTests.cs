using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dapper.Tests;

public class EmptyGridReaderTests
{
    private sealed class Row
    {
        public string Id { get; }
        public Row(string id) => Id = id;
    }

    public static IEnumerable<object[]> Modes()
    {
        for (int mode = 0; mode < 5; mode++)
            foreach (bool open in new[] { false, true })
                yield return new object[] { mode, open };
    }

    private static async Task<Row[]> ReadRows(SqlMapper.GridReader grid, int mode)
    {
        switch (mode)
        {
            case 0: return grid.Read<Row>().ToArray();
            case 1: return grid.Read<Row>(buffered: false).ToArray();
            case 2: return (await grid.ReadAsync<Row>()).ToArray();
            case 3: return (await grid.ReadAsync<Row>(buffered: false)).ToArray();
            default:
                var rows = new List<Row>();
                await foreach (var row in grid.ReadUnbufferedAsync<Row>()) rows.Add(row);
                return rows.ToArray();
        }
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task EmptyAndPopulatedGridsAdvanceAndDoNotPoisonTheCache(int mode, bool asyncCommand)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");

        connection.Open();
        connection.Execute("create table Test (Id BLOB)");
        const string query = "select Id from Test; select 42;";
        foreach (int count in new[] { 0, 1, 3, 0, 1 })
        {
            connection.Execute("delete from Test");
            for (int i = 0; i < count; i++) connection.Execute("insert into Test values (@id)", new { id = "row" + i });
            using var grid = asyncCommand ? await connection.QueryMultipleAsync(query) : connection.QueryMultiple(query);
            var rows = await ReadRows(grid, mode);
            Assert.Equal(Enumerable.Range(0, count).Select(i => "row" + i), rows.Select(row => row.Id));
            Assert.False(grid.IsConsumed);
            Assert.Equal(42, grid.ReadSingle<int>());
            Assert.True(grid.IsConsumed);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task EarlyDisposalAdvancesToTheNextGrid(int mode)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var grid = connection.QueryMultiple("select 'one' as Id union all select 'two'; select 42;");
        if (mode == 4)
        {
            await using var iterator = grid.ReadUnbufferedAsync<Row>().GetAsyncEnumerator();
            Assert.True(await iterator.MoveNextAsync());
            Assert.Equal("one", iterator.Current.Id);

        }
        else
        {
            var rows = mode == 1 ? grid.Read<Row>(false) : await grid.ReadAsync<Row>(false);
            using (var iterator = rows.GetEnumerator())
            {
                Assert.True(iterator.MoveNext());
                Assert.Equal("one", iterator.Current.Id);
            }
        }
        Assert.Equal(42, grid.ReadSingle<int>());
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task EmptyGridOnInitiallyClosedConnectionAdvancesAndCloses(int mode, bool asyncCommand)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        const string query = "select cast(null as BLOB) as Id where 0; select 42;";
        using var grid = asyncCommand ? await connection.QueryMultipleAsync(query) : connection.QueryMultiple(query);
        Assert.Empty(await ReadRows(grid, mode));
        Assert.Equal(42, grid.ReadSingle<int>());
        Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RuntimeTypeOverloadsAdvanceAfterEmptyGrid(bool asyncRead, bool buffered)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var grid = connection.QueryMultiple("select cast(null as BLOB) as Id where 0; select 42;");
        var rows = asyncRead ? await grid.ReadAsync(typeof(Row), buffered) : grid.Read(typeof(Row), buffered);
        Assert.Empty(rows);
        Assert.Equal(42, grid.ReadSingle<int>());
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task PopulatedIncompatibleColumnStillThrows(int mode, bool asyncCommand)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");

        using var grid = asyncCommand ? await connection.QueryMultipleAsync("select x'0102' as Id; select 42;") : connection.QueryMultiple("select x'0102' as Id; select 42;");
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadRows(grid, mode));
    }
}
