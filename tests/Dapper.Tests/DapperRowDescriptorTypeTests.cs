using System;
using System.ComponentModel;
using System.Data;
using Xunit;

namespace Dapper.Tests;

public class DapperRowDescriptorTypeTests
{
    private static object CreateRow(object? id, object? name)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(id ?? DBNull.Value, name ?? DBNull.Value);
        using var reader = table.CreateDataReader();
        var parser = reader.GetRowParser<object>();
        Assert.True(reader.Read());
        return parser(reader);
    }

    [Fact]
    public void NullColumnsReportFieldType()
    {
        var props = TypeDescriptor.GetProperties(CreateRow(null, null));
        Assert.Equal(typeof(int), props["Id"]!.PropertyType);
        Assert.Equal(typeof(string), props["Name"]!.PropertyType);
    }

    [Fact]
    public void NonNullColumnsReportValueType()
    {
        var props = TypeDescriptor.GetProperties(CreateRow(42, "abc"));
        Assert.Equal(typeof(int), props["Id"]!.PropertyType);
        Assert.Equal(typeof(string), props["Name"]!.PropertyType);
    }

    [Fact]
    public void RemovedFieldReportsFieldType()
    {
        var row = (System.Collections.Generic.IDictionary<string, object?>)CreateRow(42, "abc");
        Assert.True(row.Remove("Id"));
        var props = TypeDescriptor.GetProperties(row);
        Assert.Equal(typeof(int), props["Id"]!.PropertyType);
    }

    [Fact]
    public void AddedFieldWithNullValueReportsObject()
    {
        dynamic row = CreateRow(42, "abc");
        row.Extra = null;
        var props = TypeDescriptor.GetProperties((object)row);
        Assert.Equal(typeof(object), props["Extra"]!.PropertyType);
    }
}
