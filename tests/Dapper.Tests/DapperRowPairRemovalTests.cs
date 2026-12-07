using System;
using System.Collections.Generic;
using System.Data;
using Xunit;

namespace Dapper.Tests;

public class DapperRowPairRemovalTests
{
    private static IDictionary<string, object?> CreateRow(object? value)
    {
        using var table = new DataTable();
        table.Columns.Add("Value", value?.GetType() ?? typeof(int));
        table.Rows.Add(value ?? DBNull.Value);
        using var reader = table.CreateDataReader();
        var parser = reader.GetRowParser<object>();
        Assert.True(reader.Read());
        return (IDictionary<string, object?>)parser(reader);
    }

    [Theory]
    [InlineData(1, 999)]
    [InlineData(1, null)]
    [InlineData(null, 999)]
    [InlineData(null, null)]
    [InlineData(1, 1)]
    [InlineData(1, 1L)]
    public void PairRemovalMatchesDictionary(object? stored, object? requested)
    {
        var row = CreateRow(stored);
        var expected = new Dictionary<string, object?>(row);
        var pair = new KeyValuePair<string, object?>("Value", requested);
        var pairs = (ICollection<KeyValuePair<string, object?>>)row;
        var expectedPairs = (ICollection<KeyValuePair<string, object?>>)expected;

        Assert.Equal(expectedPairs.Contains(pair), pairs.Contains(pair));
        Assert.Equal(expectedPairs.Remove(pair), pairs.Remove(pair));
        Assert.Equal(expected.Count, row.Count);
        Assert.Equal(expected.ContainsKey("Value"), row.ContainsKey("Value"));
        if (expected.TryGetValue("Value", out var value)) Assert.Equal(value, row["Value"]);
    }

    [Fact]
    public void PairRemovalUsesValueEquality()
    {
        var stored = new string('a', 3);
        var requested = new string('a', 3);
        Assert.NotSame(stored, requested);
        var row = CreateRow(stored);
        var pairs = (ICollection<KeyValuePair<string, object?>>)row;

        Assert.True(pairs.Remove(new KeyValuePair<string, object?>("Value", requested)));
        Assert.Empty(row);
    }

    [Fact]
    public void MissingOrRemovedPairsAreNotRemovedAgain()
    {
        var row = CreateRow(1);
        var pairs = (ICollection<KeyValuePair<string, object?>>)row;
        Assert.False(pairs.Remove(new KeyValuePair<string, object?>("Missing", null)));
        Assert.True(row.Remove("Value"));
        Assert.False(pairs.Remove(new KeyValuePair<string, object?>("Value", null)));
        Assert.False(pairs.Remove(new KeyValuePair<string, object?>("Value", 1)));
        row.Add("Value", 2);
        Assert.False(pairs.Remove(new KeyValuePair<string, object?>("Value", 1)));
        Assert.Equal(2, row["Value"]);
        Assert.True(pairs.Remove(new KeyValuePair<string, object?>("Value", 2)));
        Assert.Empty(row);
    }

    [Fact]
    public void DictionaryRemovalStillUsesOnlyTheKey()
    {
        var row = CreateRow(1);
        Assert.True(row.Remove("Value"));
        Assert.False(row.Remove("Value"));
        Assert.Empty(row);
    }
}
