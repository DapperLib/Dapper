using System;
using System.Data;
using System.Linq;
using Dapper;
using FirebirdSql.Data.FirebirdClient;
using Xunit;

namespace Dapper.Tests;

public class LongStringParameterTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(4000, false)]
    [InlineData(4001, false)]
    [InlineData(10000, false)]
    [InlineData(0, true)]
    [InlineData(4000, true)]
    [InlineData(4001, true)]
    [InlineData(10000, true)]
    public void FirebirdAutomaticStringSizeUsesSupportedValue(int length, bool list)
    {
        using var connection = new FbConnection();
        using var command = new FbCommand("select @Value", connection);
        string value = new('x', length);
        var parameters = list ? new DynamicParameters(new { Value = new[] { value } })
            : new DynamicParameters(new { Value = value });
        parameters.AddParameters(command);
        var parameter = command.Parameters[0];
        Assert.Equal(length <= DbString.DefaultLength ? DbString.DefaultLength : length, parameter.Size);
        Assert.Equal(value, parameter.Value);
    }

    [Fact]
    public void ExplicitFirebirdStringSizesRemainCallerControlled()
    {
        using var connection = new FbConnection();
        using var command = new FbCommand("select @Value", connection);
        var parameters = new DynamicParameters();
        parameters.Add("Value", new string('x', 5000), DbType.String, size: 37);
        parameters.AddParameters(command);
        Assert.Equal(37, command.Parameters[0].Size);
    }
}
