using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Dapper.Tests;

public sealed partial class MultiMapCachePoisoningTests
{
    private sealed class ThrowingGetter(Exception error)
    {
        public int Id => throw error;
    }

    private sealed class ThrowingParameter(Exception error) : SqlMapper.ICustomQueryParameter
    {
        public void AddParameter(IDbCommand command, string name) => throw error;
    }

    public static IEnumerable<object[]> SetupFailures()
    {
        foreach (string failure in new[] { "getter", "custom parameter", "DbString", "initialization", "command text" })
        foreach (bool async in new[] { false, true })
        foreach (bool disposeThrows in new[] { false, true })
            yield return new object[] { failure, async, disposeThrows };
    }

    [Theory]
    [MemberData(nameof(SetupFailures))]
    public async Task FailedCommandSetupDisposesCommandAndPreservesOriginalError(string failure, bool async, bool disposeThrows)
    {
        var expected = new InvalidOperationException("setup failed");
        using var connection = new FakeConnection
        {
            DisposalError = disposeThrows ? new InvalidOperationException("dispose failed") : null,
            InitializationError = failure == "initialization" ? expected : null,
            CommandTextError = failure == "command text" ? expected : null
        };
        object parameters = failure switch
        {
            "getter" => new ThrowingGetter(expected),
            "custom parameter" => new { Id = new ThrowingParameter(expected) },
            "DbString" => new { Id = new DbString { IsFixedLength = true, Value = "value" } },
            _ => new { Id = 42 }
        };

        var actual = await Record.ExceptionAsync(async () =>
        {
            if (async) await connection.ExecuteAsync("select @Id", parameters);
            else connection.Execute("select @Id", parameters);
        });

        if (failure == "DbString") Assert.Contains("Length", Assert.IsType<InvalidOperationException>(actual).Message);
        else Assert.Same(expected, actual);
        Assert.Equal(1, connection.CreatedCommands);
        Assert.Equal(1, connection.DisposedCommands);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CommandsThatFinishSetupAreDisposedOnceByTheCaller(bool async, bool executionFails)
    {
        var expected = new InvalidOperationException("execute failed");
        using var connection = new FakeConnection { ExecutionError = executionFails ? expected : null };
        var actual = await Record.ExceptionAsync(async () =>
        {
            if (async) await connection.ExecuteAsync("select @Id", new { Id = 42 });
            else connection.Execute("select @Id", new { Id = 42 });
        });
        if (executionFails) Assert.Same(expected, actual); else Assert.Null(actual);
        Assert.Equal(1, connection.CreatedCommands);
        Assert.Equal(1, connection.DisposedCommands);
    }

    [Fact]
    public void ReaderRetainsCommandOwnershipUntilDisposed()
    {
        using var connection = new FakeConnection();
        using (var reader = connection.ExecuteReader("select @Id", new { Id = 42 }))
        {
            Assert.Equal(1, connection.CreatedCommands);
            Assert.Equal(0, connection.DisposedCommands);
        }
        Assert.Equal(1, connection.DisposedCommands);
    }

    [Fact]
    public void DisposalFailureAfterSuccessfulSetupIsStillReported()
    {
        var expected = new InvalidOperationException("dispose failed");
        using var connection = new FakeConnection { DisposalError = expected };
        Assert.Same(expected, Record.Exception(() => connection.Execute("select @Id", new { Id = 42 })));
        Assert.Equal(1, connection.DisposedCommands);
    }
}
