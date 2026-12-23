using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Xunit;
using static Dapper.Tests.MultiMapCachePoisoningTests;
using static Dapper.Tests.TypeMappingRegressionTests;

namespace Dapper.Tests;

public class AsyncMultiMapReadTests
{
    private const string Sql = "select Id, OtherId from Issue1594";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Buffered_ReadsRowsAsynchronously(bool typeArray)
    {
        using var cts = new CancellationTokenSource();
        var reader = new CountingReader();
        using var connection = new FakeConnection { CreateReader = _ => reader };

        var rows = await QueryAsync(connection, typeArray, Sql, (foo, bar) => (foo.Id, bar.OtherId), cts.Token);

        Assert.Equal((1, 2), Assert.Single(rows));
        Assert.Equal(0, reader.ReadCalls);
        Assert.Equal(2, reader.ReadAsyncCalls);
        Assert.Equal(0, reader.NextResultCalls);
        Assert.Equal(1, reader.NextResultAsyncCalls);
        Assert.All(reader.Tokens, token => Assert.Equal(cts.Token, token));
        Assert.True(reader.IsDisposed);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RepeatedQuery_DropsSequentialAccessOnlyWhenBufferedWithoutLongColumns(bool typeArray, bool isLong)
    {
        var actual = new List<CommandBehavior>();
        using var connection = new FakeConnection
        {
            CreateReader = behavior =>
            {
                actual.Add(behavior & CommandBehavior.SequentialAccess);
                return new CountingReader { IsLong = isLong };
            }
        };

        foreach (var flags in new[] { CommandFlags.Buffered, CommandFlags.Buffered, CommandFlags.None })
        {
            var rows = await QueryAsync(connection, typeArray, $"{Sql} where TypeArray = {typeArray} and IsLong = {isLong}", (foo, bar) => (foo.Id, bar.OtherId), flags: flags);
            Assert.Equal((1, 2), Assert.Single(rows));
        }

#if NET5_0_OR_GREATER
        var repeated = isLong ? CommandBehavior.SequentialAccess : CommandBehavior.Default;
#else
        var repeated = CommandBehavior.SequentialAccess;
#endif
        Assert.Equal(new[] { CommandBehavior.SequentialAccess, repeated, CommandBehavior.SequentialAccess }, actual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Buffered_CancelledWhileReading_StopsAndDisposesReader(bool typeArray)
    {
        using var cts = new CancellationTokenSource();
        var reader = new CountingReader();
        using var connection = new FakeConnection { CreateReader = _ => reader };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => QueryAsync(connection, typeArray, Sql, (foo, bar) =>
        {
            cts.Cancel();
            return foo.Id;
        }, cts.Token));

        Assert.True(reader.IsDisposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Buffered_ErrorAfterFirstResult_IsThrown(bool typeArray)
    {
        var expected = new InvalidOperationException("next result failed");
        var reader = new CountingReader { NextResultError = expected };
        using var connection = new FakeConnection { CreateReader = _ => reader };

        var actual = await Record.ExceptionAsync(() => QueryAsync(connection, typeArray, Sql, (foo, bar) => foo.Id));

        Assert.Same(expected, actual);
        Assert.True(reader.IsDisposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Buffered_MapThrows_ClosesConnection(bool typeArray)
    {
        var expected = new InvalidOperationException("map failed");
        using var connection = new SqliteConnection("Data Source=:memory:");

        var actual = await Record.ExceptionAsync(() => QueryAsync<int>(connection, typeArray, "select 1 as Id, 2 as OtherId", (foo, bar) => throw expected));

        Assert.Same(expected, actual);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    private static Task<IEnumerable<T>> QueryAsync<T>(IDbConnection connection, bool typeArray, string sql, Func<Foo, Bar, T> map, CancellationToken cancellationToken = default, CommandFlags flags = CommandFlags.Buffered)
    {
        var command = new CommandDefinition(sql, flags: flags, cancellationToken: cancellationToken);
        return typeArray
            ? connection.QueryAsync(command, new[] { typeof(Foo), typeof(Bar) }, values => map((Foo)values[0], (Bar)values[1]), splitOn: "OtherId")
            : connection.QueryAsync(command, map, splitOn: "OtherId");
    }

    private sealed class Foo { public int Id { get; set; } }
    private sealed class Bar { public int OtherId { get; set; } }

    private sealed class CountingReader() : SingleRowDataReader(["Id", "OtherId"], [typeof(int), typeof(int)], [1, 2])
#if NET5_0_OR_GREATER
        , IDbColumnSchemaGenerator
#endif
    {
        public bool IsLong { get; set; }
        public int ReadCalls { get; private set; }
        public int ReadAsyncCalls { get; private set; }
        public int NextResultCalls { get; private set; }
        public int NextResultAsyncCalls { get; private set; }
        public List<CancellationToken> Tokens { get; } = [];
        public Exception? NextResultError { get; set; }
        public bool IsDisposed { get; private set; }

#if NET5_0_OR_GREATER
        public ReadOnlyCollection<DbColumn> GetColumnSchema() => Array.AsReadOnly<DbColumn>([new Column(false), new Column(IsLong)]);

        private sealed class Column : DbColumn
        {
            public Column(bool isLong) => IsLong = isLong;
        }
#endif

        public override bool Read()
        {
            ReadCalls++;
            return base.Read();
        }

        public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
        {
            ReadAsyncCalls++;
            Tokens.Add(cancellationToken);
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            return base.Read();
        }

        public override bool NextResult()
        {
            NextResultCalls++;
            return NextResultError is null ? false : throw NextResultError;
        }

        public override async Task<bool> NextResultAsync(CancellationToken cancellationToken)
        {
            NextResultAsyncCalls++;
            Tokens.Add(cancellationToken);
            await Task.Yield();
            return NextResultError is null ? false : throw NextResultError;
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
