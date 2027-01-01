using System;
using System.Collections;
using System.Data;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using FakeConnection = Dapper.Tests.MultiMapCachePoisoningTests.FakeConnection;

namespace Dapper.Tests;

[Collection(NonParallelDefinition.Name)]
public class DynamicParametersCacheTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task NoCacheBypassesTemplateReaders(bool async, bool removeUnused, bool derived)
    {
        SqlMapper.PurgeQueryCache();
        using var connection = new FakeConnection();
        async Task Execute(int id, bool noCache)
        {
            object template = new { Id = id };
            DynamicParameters parameters = derived ? new ReimplementedParameters(template) : new DynamicParameters(template);
            parameters.RemoveUnused = removeUnused;
            var command = new CommandDefinition($"select @Id /* NoCache regression {id} */", parameters,
                flags: noCache ? CommandFlags.NoCache : CommandFlags.None);
            if (async) { using var reader = await connection.ExecuteReaderAsync(command); }
            else { using var reader = connection.ExecuteReader(command); }
            Assert.Equal(1, connection.LastParameterCount);
            if (parameters is ReimplementedParameters custom) Assert.Equal(1, custom.Calls);
        }
        try
        {
            await Execute(0, false);
            Assert.Equal(1, TemplateReaderCount);
            // Keep the cached query delegate, clearing only template readers.
            DynamicParameters.PurgeQueryCache();
            for (int i = 0; i < 3; i++)
            {
                await Execute(i, true);
                Assert.Equal(0, TemplateReaderCount);
            }
            await Execute(0, false);
            Assert.Equal(1, TemplateReaderCount);
        }
        finally { SqlMapper.PurgeQueryCache(); }
    }

    private sealed class ReimplementedParameters(object template) : DynamicParameters(template), SqlMapper.IDynamicParameters
    {
        public int Calls;
        void SqlMapper.IDynamicParameters.AddParameters(IDbCommand command, SqlMapper.Identity identity)
        {
            Calls++;
            base.AddParameters(command, identity);
        }
    }

    // The retained template readers have no public count API.
    private static int TemplateReaderCount => CacheCount("paramReaderCache") + CacheCount("paramReaderCacheWithUnused");

    private static int CacheCount(string field) => ((IDictionary)typeof(DynamicParameters)
        .GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Count;

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    public async Task PurgeClearsTemplateReadersBeforeNotificationAndAllowsReuse(bool async, bool noCache, bool removeUnused)
    {
        SqlMapper.PurgeQueryCache();
        using var connection = new FakeConnection();
        async Task Execute(int id)
        {
            var parameters = new DynamicParameters(new { Id = id }) { RemoveUnused = removeUnused };
            var command = new CommandDefinition($"select @Id /* {id} {async} {noCache} {removeUnused} */", parameters,
                flags: noCache ? CommandFlags.NoCache : CommandFlags.None);
            if (async)
            {
                using var reader = await connection.ExecuteReaderAsync(command);
            }
            else
            {
                using var reader = connection.ExecuteReader(command);
            }
            Assert.Equal(1, connection.LastParameterCount);
        }

        int? countAtNotification = null;
        EventHandler handler = (_, _) => countAtNotification = TemplateReaderCount;
        try
        {
            for (int i = 0; i < 3; i++) await Execute(i);
            Assert.Equal(noCache ? 0 : 3, TemplateReaderCount);
            SqlMapper.QueryCachePurged += handler;
            SqlMapper.PurgeQueryCache();
            Assert.Equal(0, TemplateReaderCount);
            Assert.Equal(0, countAtNotification);
            Assert.Equal(0, SqlMapper.GetCachedSQLCount());

            await Execute(0);
            Assert.Equal(noCache ? 0 : 1, TemplateReaderCount);
            SqlMapper.PurgeQueryCache();
            Assert.Equal(0, TemplateReaderCount);
        }
        finally
        {
            SqlMapper.QueryCachePurged -= handler;
            SqlMapper.PurgeQueryCache();
        }
    }

    [Fact]
    public async Task PurgeDoesNotWaitForAnInFlightTemplateReader()
    {
        var cache = typeof(DynamicParameters).GetField("paramReaderCache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var binder = Task.Run(() =>
        {
            lock (cache)
            {
                entered.Set();
                release.Wait();
            }
        });
        Task? purge = null;
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(30)));
            // Handler registration also purges while holding its own lock; waiting for a
            // template reader lock here could invert the order of those two locks.
            purge = Task.Run(SqlMapper.PurgeQueryCache);
            Assert.Same(purge, await Task.WhenAny(purge, Task.Delay(TimeSpan.FromSeconds(30))));
            await purge;
        }
        finally
        {
            release.Set();
            await binder;
            if (purge is not null) await purge;
        }
    }

    [Fact]
    public void PurgeRebuildsTemplateReadersAfterTypeMapChanges()
    {
        using var connection = new FakeConnection();
        DbType Bind()
        {
            using var command = connection.CreateCommand();
            command.CommandText = "select @Value /* template type map purge */";
            new DynamicParameters(new { Value = "abc" }).AddParameters(command);
            return ((IDbDataParameter)command.Parameters["Value"]).DbType;
        }
        try
        {
            SqlMapper.AddTypeMap(typeof(string), DbType.String);
            SqlMapper.PurgeQueryCache();
            Assert.Equal(DbType.String, Bind());
            SqlMapper.AddTypeMap(typeof(string), DbType.AnsiString);
            SqlMapper.PurgeQueryCache();
            Assert.Equal(DbType.AnsiString, Bind());
        }
        finally
        {
            SqlMapper.AddTypeMap(typeof(string), DbType.String);
            SqlMapper.PurgeQueryCache();
        }
    }
}
