using System;
using System.Data;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dapper.Tests;

public class RainbowDisposalTests
{
    public sealed class TestDatabase : Database<TestDatabase> { }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedDisposalLeavesTheConnectionClosed(bool initiallyOpen)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        if (initiallyOpen) connection.Open();
        var database = TestDatabase.Init(connection, 30);

        database.Dispose();
        Assert.Equal(ConnectionState.Closed, connection.State);
        database.Dispose();
        database.Dispose();
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitDisposalInsideUsingPreservesTheApplicationException(bool initiallyOpen)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        if (initiallyOpen) connection.Open();
        var expected = new InvalidOperationException("application failed");
        var actual = Record.Exception((Action)(() =>
        {
            using var database = TestDatabase.Init(connection, 30);
            database.Dispose();
            throw expected;
        }));

        Assert.Same(expected, actual);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    [Fact]
    public void NestedUsingCanDisposeTheSameDatabase()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var database = TestDatabase.Init(connection, 30))
        {
            using (database)
            {
                Assert.Equal(42, database.Query<int>("select 42").Single());
            }
            Assert.Equal(ConnectionState.Closed, connection.State);
        }
    }

    [Fact]
    public void RepeatedDisposalAfterClosingAnActiveTransactionSucceeds()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var database = TestDatabase.Init(connection, 30);
        using var transaction = database.BeginTransaction(IsolationLevel.Serializable);
        database.Dispose();
        database.Dispose();
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Null(database.Transaction);
    }
}
