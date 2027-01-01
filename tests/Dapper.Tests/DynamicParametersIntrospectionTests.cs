using System.Collections.Generic;
using System.Data;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dapper.Tests;

public class DynamicParametersIntrospectionTests
{
    [Fact]
    public void DeclaredNamesIncludeTemplateMembersBeforeSqlAssociation()
    {
        var args = new DynamicParameters(new { test = "Test" });

        Assert.Equal(new[] { "test" }, args.DeclaredParameterNames.ToArray());
        Assert.Empty(args.ParameterNames); // existing contract: not bound until SQL/command is known
        Assert.True(args.ContainsParameter("test"));
        Assert.True(args.ContainsParameter("@TEST"));
        Assert.True(args.TryFindParameter<string>("test", out var value));
        Assert.Equal("Test", value);
    }

    [Fact]
    public void ContainsAndTryFindParameterAreCaseInsensitiveWhileGetRemainsExact()
    {
        var args = new DynamicParameters(new { test = "Test" });

        Assert.True(args.ContainsParameter("TEST"));
        Assert.True(args.TryFindParameter("TEST", out string? value));
        Assert.Equal("Test", value);
        Assert.Throws<KeyNotFoundException>(() => args.Get<string>("test"));

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select @test";
        args.AddParameters(command);

        Assert.True(args.ContainsParameter("TEST"));
        Assert.True(args.TryFindParameter("TEST", out value));
        Assert.Equal("Test", value);
        Assert.Throws<KeyNotFoundException>(() => args.Get<string>("TEST"));
        Assert.Equal("Test", args.Get<string>("test"));
    }

    [Fact]
    public void DeclaredNamesCombineExplicitAndTemplateMembersAndPreferExplicitValues()
    {
        var args = new DynamicParameters();
        args.Add("explicit", 1);
        args.AddDynamicParams(new { template = 2, shared = 3 });
        args.Add("shared", 4);

        var names = args.DeclaredParameterNames.ToArray();
        Assert.Equal(3, names.Length);
        Assert.Contains("explicit", names);
        Assert.Contains("template", names);
        Assert.Contains("shared", names);
        Assert.Equal(1, args.Get<int>("explicit"));
        Assert.Equal(4, args.Get<int>("shared"));
        Assert.True(args.TryFindParameter("shared", out int shared));
        Assert.Equal(4, shared);
    }

    [Fact]
    public void TryFindParameterDistinguishesPresentNullTemplateMemberFromMissingMember()
    {
        var args = new DynamicParameters(new { Value = (string?)null, Other = 1 });

        Assert.Contains("Value", args.DeclaredParameterNames);
        Assert.True(args.ContainsParameter("value"));
        Assert.True(args.TryFindParameter("value", out string? value));
        Assert.Null(value);
        Assert.False(args.TryFindParameter("Missing", out int _));
    }

    [Fact]
    public void TemplateMemberDiscoveryUsesSameHiddenMemberRulesAsParameterBinding()
    {
        var args = new DynamicParameters(new Derived());

        Assert.Equal(new[] { "Value" }, args.DeclaredParameterNames.ToArray());
        Assert.True(args.TryFindParameter("Value", out int value));
        Assert.Equal(2, value);
    }

    [Fact]
    public void SqlBuilderTemplateDeclaredNamesIncludeTemplateMembersBeforeQuery()
    {
        var builder = new SqlBuilder();
        var template = builder.AddTemplate("select @Used, @Nullable /**where**/", new
        {
            Used = 1,
            Unused = 2,
            Nullable = (string?)null
        });
        builder.Where("@clause = 3", new { clause = 3, clauseUnused = 4 });

        var args = Assert.IsType<DynamicParameters>(template.Parameters);

        Assert.Empty(args.ParameterNames);
        Assert.Contains("Used", args.DeclaredParameterNames);
        Assert.Contains("Unused", args.DeclaredParameterNames);
        Assert.Contains("Nullable", args.DeclaredParameterNames);
        Assert.Contains("clause", args.DeclaredParameterNames);
        Assert.Contains("clauseUnused", args.DeclaredParameterNames);

        Assert.Equal(2, args.TryFindParameter<int>("Unused", out var unused) ? unused : -1);
        Assert.True(args.TryFindParameter("Nullable", out string? nullable));
        Assert.Null(nullable);
    }

    [Fact]
    public void SqlBuilderTemplateFiltersTemplateMembersWhenExecuted()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var builder = new SqlBuilder();
        var template = builder.AddTemplate("select @Used /**where**/", new { Used = 1, Unused = 2 });
        builder.Where("@clause = 3", new { clause = 3, clauseUnused = 4 });

        Assert.Equal(1, connection.ExecuteScalar<int>(template.RawSql, template.Parameters));

        var args = Assert.IsType<DynamicParameters>(template.Parameters);
        Assert.Contains("Used", args.ParameterNames);
        Assert.Contains("clause", args.ParameterNames);
        Assert.DoesNotContain("Unused", args.ParameterNames);
        Assert.DoesNotContain("clauseUnused", args.ParameterNames);
        Assert.Contains("Unused", args.DeclaredParameterNames);
        Assert.Contains("clauseUnused", args.DeclaredParameterNames);
        Assert.Equal(1, args.Get<int>("Used"));
        Assert.Equal(3, args.Get<int>("clause"));
        Assert.Throws<KeyNotFoundException>(() => args.Get<int>("Unused"));
        Assert.True(args.TryFindParameter("Unused", out int unused));
        Assert.Equal(2, unused);
    }

    [Fact]
    public void CaseCollidingExplicitParameterWinsBeforeAndAfterBinding()
    {
        var args = new DynamicParameters();
        args.Add("Shared", 4);
        args.AddDynamicParams(new { shared = 3 });

        AssertExplicitParameterWins(args);

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select @shared, @Shared";
        args.AddParameters(command);

        AssertExplicitParameterWins(args);
    }

    private static void AssertExplicitParameterWins(DynamicParameters args)
    {
        Assert.Equal(new[] { "Shared" }, args.DeclaredParameterNames.ToArray());
        Assert.True(args.ContainsParameter("SHARED"));
        Assert.True(args.TryFindParameter("shared", out int value));
        Assert.Equal(4, value);
        Assert.True(args.TryFindParameter("SHARED", out value));
        Assert.Equal(4, value);
    }

    [Fact]
    public void TryFindParameterReadsCurrentMutableTemplateValueUntilBound()
    {
        var template = new MutableTemplate { Value = 1 };
        var args = new DynamicParameters(template);

        Assert.True(args.TryFindParameter("Value", out int value));
        Assert.Equal(1, value);

        template.Value = 2;
        Assert.True(args.TryFindParameter("Value", out value));
        Assert.Equal(2, value);

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select @Value";
        args.AddParameters(command);
        Assert.Equal(2, command.Parameters["Value"].Value);

        // After binding, the attached parameter value is authoritative.
        template.Value = 3;
        Assert.True(args.TryFindParameter("Value", out value));
        Assert.Equal(2, value);
        Assert.Equal(2, args.Get<int>("Value"));
    }

    [Fact]
    public void LaterTemplateMemberWinsBeforeBindingAndBoundParameterWinsAfterBinding()
    {
        var args = new DynamicParameters();
        args.AddDynamicParams(new { Foo = 1 });
        args.AddDynamicParams(new { Foo = 2 });

        Assert.Equal(new[] { "Foo" }, args.DeclaredParameterNames.ToArray());
        Assert.True(args.TryFindParameter("Foo", out int value));
        Assert.Equal(2, value);

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select @Foo";
        args.AddParameters(command);

        Assert.Equal(1, command.Parameters.Count);
        Assert.Equal(2, command.Parameters["Foo"].Value);
        Assert.Equal(new[] { "Foo" }, args.DeclaredParameterNames.ToArray());
        Assert.True(args.TryFindParameter("Foo", out value));
        Assert.Equal(2, value);
    }

    [Fact]
    public void CaseInsensitiveDuplicateTemplateNamesUseLastDeclarationUntilBound()
    {
        var args = new DynamicParameters();
        args.AddDynamicParams(new { Foo = 1 });
        args.AddDynamicParams(new { foo = 2 });

        Assert.Equal(new[] { "Foo" }, args.DeclaredParameterNames.ToArray());
        Assert.True(args.TryFindParameter("Foo", out int value));
        Assert.Equal(2, value);
        Assert.True(args.TryFindParameter("FOO", out value));
        Assert.Equal(2, value);

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select @Foo";
        args.AddParameters(command);

        // SQLite's parameter collection is case-sensitive, so binding produces two physical
        // parameters; PostgreSQL/SQL Server-style collections overwrite the earlier one.
        // Either way, introspection reads the actual bound parameter once bound.
        Assert.Equal(1, ((IDbDataParameter)command.Parameters["Foo"]).Value);
        Assert.Equal(2, ((IDbDataParameter)command.Parameters["foo"]).Value);
        Assert.Equal(new[] { "Foo" }, args.DeclaredParameterNames.ToArray());
        Assert.True(args.TryFindParameter("Foo", out value));
        Assert.Equal(1, value);
        Assert.True(args.TryFindParameter("foo", out value));
        Assert.Equal(2, value);
    }

    [Fact]
    public void TryFindParameterAfterBindingReadsBoundValueForCustomQueryParameter()
    {
        var args = new DynamicParameters(new { name = new DbString { Value = "abc", IsAnsi = true } });

        Assert.True(args.TryFindParameter("name", out DbString? declared));
        Assert.Equal("abc", declared!.Value);

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select @name";
        args.AddParameters(command);

        var parameter = (IDbDataParameter)command.Parameters["name"];
        Assert.Equal("abc", parameter.Value);
        Assert.Equal(DbType.AnsiString, parameter.DbType);
        Assert.Equal("abc", args.Get<string>("name"));
        Assert.True(args.TryFindParameter("name", out string? bound));
        Assert.Equal("abc", bound);
    }

    [Fact]
    public void TryFindParameterAfterBindingReadsBoundValueForTypeHandler()
    {
        SqlMapper.AddTypeHandler(new HandledValueHandler());
        var args = new DynamicParameters(new { payload = new HandledValue(7) });

        Assert.True(args.TryFindParameter("payload", out HandledValue declared));
        Assert.Equal(7, declared.Value);

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select @payload";
        args.AddParameters(command);

        var parameter = (IDbDataParameter)command.Parameters["payload"];
        Assert.Equal("7", parameter.Value);
        Assert.Equal(DbType.AnsiString, parameter.DbType);
        Assert.Equal("7", args.Get<string>("payload"));
        Assert.True(args.TryFindParameter("payload", out string? bound));
        Assert.Equal("7", bound);
    }

    [Fact]
    public void CustomQueryParameterWithDifferentPhysicalNameKeepsLogicalAndBoundViewsSeparate()
    {
        var custom = new RenamedCustomParameter("physical", 42);
        var args = new DynamicParameters(new { custom });

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select @custom";
        args.AddParameters(command);

        Assert.Equal(1, command.Parameters.Count);
        Assert.Equal(42, ((IDbDataParameter)command.Parameters["physical"]).Value);
        Assert.Equal(new[] { "custom" }, args.DeclaredParameterNames.ToArray());
        Assert.Equal(new[] { "physical" }, args.ParameterNames.ToArray());
        Assert.True(args.ContainsParameter("custom"));
        Assert.True(args.ContainsParameter("physical"));
        Assert.True(args.TryFindParameter("custom", out RenamedCustomParameter? source));
        Assert.Same(custom, source);
        Assert.True(args.TryFindParameter("physical", out int physical));
        Assert.Equal(42, physical);
    }

    [Fact]
    public void ListExpansionExposesLogicalListAndPhysicalParameters()
    {
        var ids = new[] { 1, 2, 3 };
        var args = new DynamicParameters(new { ids });

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select @ids";
        args.AddParameters(command);

        Assert.Equal(3, command.Parameters.Count);
        Assert.Equal(1, ((IDbDataParameter)command.Parameters["ids1"]).Value);
        Assert.Equal(2, ((IDbDataParameter)command.Parameters["ids2"]).Value);
        Assert.Equal(3, ((IDbDataParameter)command.Parameters["ids3"]).Value);
        Assert.Equal(new[] { "ids" }, args.DeclaredParameterNames.ToArray());
        Assert.Equal(new[] { "ids1", "ids2", "ids3" }, args.ParameterNames.ToArray());
        Assert.True(args.TryFindParameter("ids", out int[]? source));
        Assert.Same(ids, source);
        Assert.True(args.TryFindParameter("ids1", out int first));
        Assert.Equal(1, first);
        Assert.False(args.TryFindParameter("ids4", out int _));
    }

    private sealed class MutableTemplate
    {
        public int Value { get; set; }
    }

    private readonly struct HandledValue
    {
        public HandledValue(int value) => Value = value;
        public int Value { get; }
    }

    private sealed class HandledValueHandler : SqlMapper.TypeHandler<HandledValue>
    {
        public override void SetValue(IDbDataParameter parameter, HandledValue value)
        {
            parameter.DbType = DbType.AnsiString;
            parameter.Value = value.Value.ToString();
        }

        public override HandledValue Parse(object value) => throw new System.NotSupportedException();
    }

    private sealed class RenamedCustomParameter : SqlMapper.ICustomQueryParameter
    {
        private readonly string name;
        private readonly int value;

        public RenamedCustomParameter(string name, int value)
        {
            this.name = name;
            this.value = value;
        }

        public void AddParameter(IDbCommand command, string parameterName)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
    }

    private class Base
    {
        public int Value => 1;
    }

    private sealed class Derived : Base
    {
        public new int Value => 2;
    }
}
