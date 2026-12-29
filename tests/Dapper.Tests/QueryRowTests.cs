using System;
using System.Data;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dapper.Tests;

[Collection(NonParallelDefinition.Name)]
public class QueryRowTests
{
    [Fact]
    public void SetDefaults_RestoresCancellationOnQueryRowFailure()
    {
        var oldSetting = SqlMapper.Settings.SkipCommandCancellationOnQueryRowFailure;
        try
        {
            SqlMapper.Settings.SkipCommandCancellationOnQueryRowFailure = true;
            SqlMapper.Settings.SetDefaults();
            Assert.False(SqlMapper.Settings.SkipCommandCancellationOnQueryRowFailure);
        }
        finally
        {
            SqlMapper.Settings.SkipCommandCancellationOnQueryRowFailure = oldSetting;
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void QuerySingle_CancelsOnlyOnFailureUnlessOptedOut(int rowCount, bool skipCancellation)
    {
        var oldSetting = SqlMapper.Settings.SkipCommandCancellationOnQueryRowFailure;
        try
        {
            SqlMapper.Settings.SkipCommandCancellationOnQueryRowFailure = skipCancellation;
            using var connection = new TrackingConnection();
            if (rowCount == 1)
            {
                Assert.Equal(1, connection.QuerySingle<int>("select 1"));
            }
            else
            {
                string sql = rowCount == 0 ? "select 1 where 0 = 1" : "select 1 union all select 2";
                var expected = Assert.Throws<InvalidOperationException>(() => Enumerable.Range(1, rowCount).Single());
                var actual = Assert.Throws<InvalidOperationException>(() => connection.QuerySingle<int>(sql));
                Assert.Equal(expected.Message, actual.Message);
            }

            var command = Assert.IsType<TrackingCommand>(connection.LastCommand);
            Assert.Equal(rowCount != 1 && !skipCancellation, command.CancelCalled);
            Assert.True(command.IsDisposed);
            Assert.True(command.LastReader?.IsClosed);
        }
        finally
        {
            SqlMapper.Settings.SkipCommandCancellationOnQueryRowFailure = oldSetting;
        }
    }

    private sealed class TrackingConnection : IDbConnection
    {
        private readonly SqliteConnection _inner = new("Data Source=:memory:");

        public TrackingConnection() => _inner.Open();

#pragma warning disable CS8767 // Nullability of reference types in type of parameter doesn't match implicitly implemented member.
        public string ConnectionString { get => _inner.ConnectionString; set => _inner.ConnectionString = value; }
#pragma warning restore CS8767

        public int ConnectionTimeout => _inner.ConnectionTimeout;
        public string Database => _inner.Database;
        public ConnectionState State => _inner.State;
        public TrackingCommand? LastCommand { get; private set; }

        public IDbTransaction BeginTransaction() => _inner.BeginTransaction();
        public IDbTransaction BeginTransaction(IsolationLevel il) => _inner.BeginTransaction(il);
        public void ChangeDatabase(string databaseName) => _inner.ChangeDatabase(databaseName);
        public void Close() => _inner.Close();
        public IDbCommand CreateCommand() => LastCommand = new TrackingCommand(_inner.CreateCommand());
        public void Dispose() => _inner.Dispose();
        public void Open() => _inner.Open();
    }

    private sealed class TrackingCommand(IDbCommand inner) : IDbCommand
    {
#pragma warning disable CS8767 // Nullability of reference types in type of parameter doesn't match implicitly implemented member.
        public string CommandText { get => inner.CommandText; set => inner.CommandText = value; }
#pragma warning restore CS8767

        public int CommandTimeout { get => inner.CommandTimeout; set => inner.CommandTimeout = value; }
        public CommandType CommandType { get => inner.CommandType; set => inner.CommandType = value; }
        public IDbConnection? Connection { get => inner.Connection; set => inner.Connection = value; }
        public IDataParameterCollection Parameters => inner.Parameters;
        public IDbTransaction? Transaction { get => inner.Transaction; set => inner.Transaction = value; }
        public UpdateRowSource UpdatedRowSource { get => inner.UpdatedRowSource; set => inner.UpdatedRowSource = value; }
        public bool CancelCalled { get; private set; }
        public bool IsDisposed { get; private set; }
        public IDataReader? LastReader { get; private set; }

        public void Cancel() => CancelCalled = true;
        public IDbDataParameter CreateParameter() => inner.CreateParameter();

        public void Dispose()
        {
            IsDisposed = true;
            inner.Dispose();
        }

        public int ExecuteNonQuery() => inner.ExecuteNonQuery();
        public IDataReader ExecuteReader() => ExecuteReader(CommandBehavior.Default);
        public IDataReader ExecuteReader(CommandBehavior behavior) => LastReader = inner.ExecuteReader(behavior);
        public object? ExecuteScalar() => inner.ExecuteScalar();
        public void Prepare() => inner.Prepare();
    }
}
