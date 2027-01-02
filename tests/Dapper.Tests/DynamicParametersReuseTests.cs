using System.Data;
using Xunit;
using FakeConnection = Dapper.Tests.MultiMapCachePoisoningTests.FakeConnection;

namespace Dapper.Tests;

public class DynamicParametersReuseTests
{
    private sealed class Order
    {
        public int Id { get; set; }
        public int Total { get; set; }
    }

    // binds the parameters to a new command, lets the "server" assign the value, and completes the callbacks
    private static ParameterDirection Execute(DynamicParameters parameters, string sql, string name, object value)
    {
        using var connection = new FakeConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        parameters.AddParameters(command);
        var parameter = command.Parameters[name];
        parameter.Value = value;
        ((SqlMapper.IParameterCallbacks)parameters).OnCompleted();
        return parameter.Direction;
    }

    [Fact]
    public void OutputFromTemplateIsReadFromTheLatestCommand()
    {
        var order = new Order { Id = 1 };
        var parameters = new DynamicParameters(order).Output(order, x => x.Total);

        for (int total = 10; total <= 30; total += 10)
        {
            var direction = Execute(parameters, "select @Total = Total from Orders where Id = @Id", "Total", total);
            Assert.Equal(ParameterDirection.InputOutput, direction);
            Assert.Equal(total, order.Total);
            Assert.Equal(total, parameters.Get<int>("Total"));
        }
    }

    [Fact]
    public void GetReadsTemplateParameterFromTheLatestCommand()
    {
        var parameters = new DynamicParameters(new Order { Id = 1 });

        Execute(parameters, "select @Id", "Id", 10);
        Assert.Equal(10, parameters.Get<int>("Id"));

        Execute(parameters, "select @Id", "Id", 20);
        Assert.Equal(20, parameters.Get<int>("Id"));
    }

    [Fact]
    public void ExplicitParameterStillReplacesTemplateParameter()
    {
        var parameters = new DynamicParameters(new Order { Id = 1 });
        using var connection = new FakeConnection();

        connection.Execute("select @Id", parameters);
        Assert.Equal(1, Assert.Single(connection.LastParameterValues));

        parameters.Add("Id", 2);
        for (int i = 0; i < 2; i++)
        {
            connection.Execute("select @Id", parameters);
            Assert.Equal(2, Assert.Single(connection.LastParameterValues));
        }
    }
}
