using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dapper.Tests;

public class RainbowCommandSettingsTests
{
    private const int DatabaseTimeout = 42;

    public sealed class TestDatabase : Database<TestDatabase> { }

    private sealed class RecordingConnection : SqliteConnection
    {
        public RecordingConnection() : base("Data Source=:memory:") { }

        private SqliteCommand? LastCommand { get; set; }

        private bool Recording { get; set; }

        public override SqliteCommand CreateCommand()
        {
            var command = base.CreateCommand();
            if (Recording)
            {
                // SqliteConnection assigns the active transaction to new commands. Other providers,
                // such as SqlClient, don't, so clear it to see what the caller passes.
                command.Transaction = null;
                LastCommand = command;
            }
            return command;
        }

        public async Task<SqliteCommand> RecordAsync(Func<Task> query)
        {
            Recording = true;
            try
            {
                await query();
            }
            finally
            {
                Recording = false;
            }
            return LastCommand!;
        }
    }

    private static readonly Dictionary<string, Func<TestDatabase, IDbTransaction?, int?, Task>> multiMapAndGridQueries = new()
    {
        ["Query2"] = (db, tran, timeout) => Run(() => db.Query<long, long, long>("select 1 as Id, 2 as Id", (a, b) => a + b, transaction: tran, commandTimeout: timeout)),
        ["Query3"] = (db, tran, timeout) => Run(() => db.Query<long, long, long, long>("select 1 as Id, 2 as Id, 3 as Id", (a, b, c) => a + b + c, transaction: tran, commandTimeout: timeout)),
        ["Query4"] = (db, tran, timeout) => Run(() => db.Query<long, long, long, long, long>("select 1 as Id, 2 as Id, 3 as Id, 4 as Id", (a, b, c, d) => a + b + c + d, transaction: tran, commandTimeout: timeout)),
        ["Query5"] = (db, tran, timeout) => Run(() => db.Query<long, long, long, long, long, long>("select 1 as Id, 2 as Id, 3 as Id, 4 as Id, 5 as Id", (a, b, c, d, e) => a + b + c + d + e, transaction: tran, commandTimeout: timeout)),
        ["QueryMultiple"] = (db, tran, timeout) => Run(() => db.QueryMultiple("select 1", transaction: tran, commandTimeout: timeout).Dispose()),
        ["QueryAsync2"] = (db, tran, timeout) => db.QueryAsync<long, long, long>("select 1 as Id, 2 as Id", (a, b) => a + b, transaction: tran, commandTimeout: timeout),
        ["QueryAsync3"] = (db, tran, timeout) => db.QueryAsync<long, long, long, long>("select 1 as Id, 2 as Id, 3 as Id", (a, b, c) => a + b + c, transaction: tran, commandTimeout: timeout),
        ["QueryAsync4"] = (db, tran, timeout) => db.QueryAsync<long, long, long, long, long>("select 1 as Id, 2 as Id, 3 as Id, 4 as Id", (a, b, c, d) => a + b + c + d, transaction: tran, commandTimeout: timeout),
        ["QueryAsync5"] = (db, tran, timeout) => db.QueryAsync<long, long, long, long, long, long>("select 1 as Id, 2 as Id, 3 as Id, 4 as Id, 5 as Id", (a, b, c, d, e) => a + b + c + d + e, transaction: tran, commandTimeout: timeout),
        ["QueryMultipleAsync"] = async (db, tran, timeout) => (await db.QueryMultipleAsync("select 1", transaction: tran, commandTimeout: timeout)).Dispose(),
    };

    public static TheoryData<string> MultiMapAndGridQueries()
    {
        var data = new TheoryData<string>();
        foreach (var name in multiMapAndGridQueries.Keys) data.Add(name);
        return data;
    }

    private static Task Run(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DynamicQueryUsesTheDatabaseTimeout(bool async)
    {
        using var connection = new RecordingConnection();
        connection.Open();
        using var database = TestDatabase.Init(connection, DatabaseTimeout);

        var command = await connection.RecordAsync(() => async
            ? database.QueryAsync("select 1 as Id")
            : Run(() => database.Query("select 1 as Id")));

        Assert.Equal(DatabaseTimeout, command.CommandTimeout);
    }

    [Theory]
    [MemberData(nameof(MultiMapAndGridQueries))]
    public async Task UsesTheDatabaseTimeoutAndTransactionByDefault(string query)
    {
        using var connection = new RecordingConnection();
        connection.Open();
        using var database = TestDatabase.Init(connection, DatabaseTimeout);
        using DbTransaction transaction = database.BeginTransaction(IsolationLevel.Serializable);

        var command = await connection.RecordAsync(() => multiMapAndGridQueries[query](database, null, null));

        Assert.Equal(DatabaseTimeout, command.CommandTimeout);
        Assert.Same(transaction, command.Transaction);
    }

    [Theory]
    [MemberData(nameof(MultiMapAndGridQueries))]
    public async Task ExplicitTimeoutAndTransactionTakePrecedence(string query)
    {
        using var connection = new RecordingConnection();
        connection.Open();
        using var database = TestDatabase.Init(connection, DatabaseTimeout);
        using var transaction = connection.BeginTransaction();

        var command = await connection.RecordAsync(() => multiMapAndGridQueries[query](database, transaction, 7));

        Assert.Equal(7, command.CommandTimeout);
        Assert.Same(transaction, command.Transaction);
    }
}
