using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Common;
using Xunit;

namespace Dapper.Tests;

/// <summary>
/// Regression tests for the 2.1.86 direct-unbox gate changes (#2231, #2234): array columns into
/// interface members, and sql_variant (object-reported) columns into primitive members. These run
/// against a mock reader so every column-type shape can be pinned exactly, in particular the
/// Npgsql 7/8/10 shape where GetFieldType reports typeof(Array) rather than the concrete array type.
/// </summary>
public class TypeMappingRegressionTests
{
    internal class SingleRowDataReader : DbDataReader
    {
        private readonly string[] _names;
        private readonly Type[] _types;
        private readonly object[] _values;
        private bool _read;

        public SingleRowDataReader(string[] names, Type[] types, object[] values)
        {
            _names = names;
            _types = types;
            _values = values;
        }

        public override object this[int ordinal] => _values[ordinal];
        public override object this[string name] => _values[GetOrdinal(name)];
        public override int FieldCount => _names.Length;
        public override string GetName(int ordinal) => _names[ordinal];
        public override int GetOrdinal(string name) => Array.IndexOf(_names, name);
        public override Type GetFieldType(int ordinal) => _types[ordinal];
        public override object GetValue(int ordinal) => _values[ordinal];
        public override bool IsDBNull(int ordinal) => _values[ordinal] is null or DBNull;
        public override bool Read()
        {
            if (_read) return false;
            _read = true;
            return true;
        }

        public override bool HasRows => true;
        public override bool IsClosed => false;
        public override int RecordsAffected => 1;
        public override int Depth => 0;
        public override bool GetBoolean(int ordinal) => (bool)_values[ordinal];
        public override byte GetByte(int ordinal) => (byte)_values[ordinal];
        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => 0;
        public override char GetChar(int ordinal) => (char)_values[ordinal];
        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => 0;
        public override string GetDataTypeName(int ordinal) => _types[ordinal].Name;
        public override DateTime GetDateTime(int ordinal) => (DateTime)_values[ordinal];
        public override decimal GetDecimal(int ordinal) => (decimal)_values[ordinal];
        public override double GetDouble(int ordinal) => (double)_values[ordinal];
        public override IEnumerator GetEnumerator() => throw new NotSupportedException();
        public override float GetFloat(int ordinal) => (float)_values[ordinal];
        public override Guid GetGuid(int ordinal) => (Guid)_values[ordinal];
        public override short GetInt16(int ordinal) => (short)_values[ordinal];
        public override int GetInt32(int ordinal) => (int)_values[ordinal];
        public override long GetInt64(int ordinal) => (long)_values[ordinal];
        public override string GetString(int ordinal) => (string)_values[ordinal];
        public override T GetFieldValue<T>(int ordinal) => (T)_values[ordinal];
        public override int GetValues(object[] values)
        {
            Array.Copy(_values, values, _values.Length);
            return _values.Length;
        }
        public override bool NextResult() => false;
    }

    private static TRow ParseSingleColumn<TRow>(Type columnType, object value)
    {
        using var reader = new SingleRowDataReader(["X"], [columnType], [value]);
        var parser = reader.GetRowParser<TRow>();
        reader.Read();
        return parser(reader);
    }

    private class RoListRow { public IReadOnlyList<short>? X { get; set; } }
    private class EnumerableRow { public IEnumerable<int>? X { get; set; } }
    private class ArrayRow { public short[]? X { get; set; } }
    private class BoolRow { public bool X { get; set; } }
    private class NullableBoolRow { public bool? X { get; set; } }
    private class LongRow { public long X { get; set; } }
    private class StringRow { public string? X { get; set; } }
    private class GuidRow { public Guid X { get; set; } }
    private class NullableGuidRow { public Guid? X { get; set; } }

    private record BoolConstructorRow(bool X);
    private record NullableBoolConstructorRow(bool? X);

    [Fact] // #1966
    public void NumericColumns_ToBooleanConstructorsMatchProperties()
    {
        object[] values = [(sbyte)-1, (byte)1, (short)-1, (ushort)1, 0, 1, -1, 1u, -1L, 1UL, 1f, 1d, 0m, 0.5m];
        foreach (var value in values)
        {
            var type = value.GetType();
            Assert.Equal(ParseSingleColumn<BoolRow>(type, value).X, ParseSingleColumn<BoolConstructorRow>(type, value).X);
            Assert.Equal(ParseSingleColumn<NullableBoolRow>(type, value).X, ParseSingleColumn<NullableBoolConstructorRow>(type, value).X);
        }
    }

    [Theory]
    [InlineData(typeof(int))]
    [InlineData(typeof(decimal))]
    public void NullNumericColumn_ToNullableBooleanConstructor(Type type)
    {
        Assert.Null(ParseSingleColumn<NullableBoolConstructorRow>(type, DBNull.Value).X);
    }

    [Theory]
    [InlineData(typeof(DayOfWeek))]
    [InlineData(typeof(char))]
    [InlineData(typeof(DateTime))]
    [InlineData(typeof(string))]
    [InlineData(typeof(object))]
    public void BooleanConstructor_DoesNotMatchNonNumericColumns(Type type)
    {
        Assert.Null(new DefaultTypeMap(typeof(BoolConstructorRow)).FindConstructor(["X"], [type]));
    }

    private class OverloadedRow
    {
        public OverloadedRow(bool x) => X = x;
        public OverloadedRow(bool? x) => X = x;
        private OverloadedRow(int x) => X = x;
        private OverloadedRow(decimal x) => X = x;
        public object? X { get; }
    }

    [Fact]
    public void NumericColumn_PrefersMatchingConstructorOverBooleanConversions()
    {
        Assert.Equal(42, ParseSingleColumn<OverloadedRow>(typeof(int), 42).X);
        Assert.Equal(0.5m, ParseSingleColumn<OverloadedRow>(typeof(decimal), 0.5m).X);
    }

    [Fact]
    public void NumericColumn_DoesNotChooseBetweenBooleanConversions()
    {
        Assert.Null(new DefaultTypeMap(typeof(OverloadedRow)).FindConstructor(["X"], [typeof(long)]));
    }

    [Fact] // #2231: Npgsql 9.0.0-9.0.4 report the concrete array type
    public void ArrayColumn_ConcreteType_ToInterfaceMember()
    {
        var row = ParseSingleColumn<RoListRow>(typeof(short[]), new short[] { 1, 2, 3 });
        Assert.Equal(new short[] { 1, 2, 3 }, row.X);
    }

    [Fact] // #2231: Npgsql 7, 8 and 10 report array columns as typeof(Array), which does not
    // implement IReadOnlyList<T>; only the runtime value proves the match, so this shape
    // requires the runtime-checked castclass, not a static assignability test
    public void ArrayColumn_WeakType_ToInterfaceMember()
    {
        var row = ParseSingleColumn<RoListRow>(typeof(Array), new short[] { 1, 2, 3 });
        Assert.Equal(new short[] { 1, 2, 3 }, row.X);
    }

    [Fact]
    public void ArrayColumn_WeakType_ToEnumerableMember()
    {
        var row = ParseSingleColumn<EnumerableRow>(typeof(Array), new[] { 10, 20, 30 });
        Assert.Equal(new[] { 10, 20, 30 }, row.X);
    }

    [Fact]
    public void ArrayColumn_WeakType_ToArrayMember()
    {
        var row = ParseSingleColumn<ArrayRow>(typeof(Array), new short[] { 1, 2 });
        Assert.Equal(new short[] { 1, 2 }, row.X);
    }

    [Fact] // #2234: sql_variant holding an int must coerce, not blind-unbox
    public void ObjectColumn_Int32_ToBool()
        => Assert.True(ParseSingleColumn<BoolRow>(typeof(object), 1).X);

    [Fact]
    public void ObjectColumn_Int32_ToNullableBool()
        => Assert.False(ParseSingleColumn<NullableBoolRow>(typeof(object), 0).X);

    [Fact]
    public void ObjectColumn_Int32_ToLong()
        => Assert.Equal(42L, ParseSingleColumn<LongRow>(typeof(object), 42).X);

    [Fact]
    public void ObjectColumn_Int32_ToString()
        => Assert.Equal("42", ParseSingleColumn<StringRow>(typeof(object), 42).X);

    [Fact] // TypeCode.Object targets keep the direct unbox of the runtime box
    public void ObjectColumn_Guid_ToGuid()
    {
        var guid = Guid.NewGuid();
        Assert.Equal(guid, ParseSingleColumn<GuidRow>(typeof(object), guid).X);
    }

    [Fact]
    public void ObjectColumn_Guid_ToNullableGuid()
    {
        var guid = Guid.NewGuid();
        Assert.Equal(guid, ParseSingleColumn<NullableGuidRow>(typeof(object), guid).X);
    }

    private class IntRow { public int X { get; set; } }
    private class ShortRow { public short X { get; set; } }
    private class SByteRow { public sbyte X { get; set; } }
    private class NullableLongRow { public long? X { get; set; } }
    private class FloatRow { public float X { get; set; } }
    private class DoubleRow { public double X { get; set; } }
    private enum LongEnum : long { Big = 3_000_000_000 }
    private class LongEnumRow { public LongEnum X { get; set; } }

    [Fact] // #753: the value must be zero-extended, not sign-extended
    public void UInt32Column_AboveInt32MaxValue_KeepsItsValue()
    {
        const uint value = 3_000_000_000;
        Assert.Equal(3_000_000_000L, ParseSingleColumn<LongRow>(typeof(uint), value).X);
        Assert.Equal(3_000_000_000L, ParseSingleColumn<NullableLongRow>(typeof(uint), value).X);
        Assert.Equal(LongEnum.Big, ParseSingleColumn<LongEnumRow>(typeof(uint), value).X);
        Assert.Equal(3_000_000_000d, ParseSingleColumn<DoubleRow>(typeof(uint), value).X);
        Assert.Equal(3_000_000_000f, ParseSingleColumn<FloatRow>(typeof(uint), value).X);
    }

    [Fact]
    public void UInt64Column_AboveInt64MaxValue_KeepsItsValueAsFloatingPoint()
    {
        const ulong value = 10_000_000_000_000_000_000;
        Assert.Equal(1e19d, ParseSingleColumn<DoubleRow>(typeof(ulong), value).X);
        Assert.Equal(1e19f, ParseSingleColumn<FloatRow>(typeof(ulong), value).X);
    }

    [Fact] // same outcome as the scalar path (Query<int> etc), which uses Convert.ChangeType
    public void UnsignedColumn_OutOfRangeForSignedMember_Overflows()
    {
        AssertOverflows<IntRow>(3_000_000_000u);
        AssertOverflows<ShortRow>(uint.MaxValue);
        AssertOverflows<SByteRow>(uint.MaxValue);
        AssertOverflows<LongRow>(ulong.MaxValue);
        AssertOverflows<IntRow>(ulong.MaxValue);

        static void AssertOverflows<TRow>(object value)
        {
            var ex = Assert.ThrowsAny<Exception>(() => ParseSingleColumn<TRow>(value.GetType(), value));
            Assert.IsType<OverflowException>(ex.GetBaseException());
        }
    }

    [Fact]
    public void UnsignedColumn_InRangeForSignedMember()
    {
        Assert.Equal(int.MaxValue, ParseSingleColumn<IntRow>(typeof(uint), (uint)int.MaxValue).X);
        Assert.Equal(long.MaxValue, ParseSingleColumn<LongRow>(typeof(ulong), (ulong)long.MaxValue).X);
        Assert.Equal(short.MaxValue, ParseSingleColumn<ShortRow>(typeof(ushort), (ushort)short.MaxValue).X);
        Assert.Equal(200, ParseSingleColumn<IntRow>(typeof(byte), (byte)200).X);
        Assert.True(ParseSingleColumn<BoolRow>(typeof(uint), 3_000_000_000u).X);
    }

#if NET6_0_OR_GREATER
    private class DateOnlyRow { public DateOnly X { get; set; } }
    private class NullableTimeOnlyRow { public TimeOnly? X { get; set; } }
    private class DateTimeRow { public DateTime X { get; set; } }

    [Fact] // the #2228 conversions must survive any change to the unbox gate
    public void DateTimeColumn_ToDateOnly()
        => Assert.Equal(new DateOnly(2021, 1, 1), ParseSingleColumn<DateOnlyRow>(typeof(DateTime), new DateTime(2021, 1, 1)).X);

    [Fact] // TimeSpan and TimeOnly? are both TypeCode.Object, but a value-type target
    // under that pairing must take the flexible-convert path, never a direct unbox
    public void TimeSpanColumn_ToNullableTimeOnly()
        => Assert.Equal(new TimeOnly(3, 3, 3), ParseSingleColumn<NullableTimeOnlyRow>(typeof(TimeSpan), new TimeSpan(3, 3, 3)).X);

    [Fact]
    public void DateOnlyColumn_ToDateTime()
        => Assert.Equal(new DateTime(2021, 1, 1), ParseSingleColumn<DateTimeRow>(typeof(DateOnly), new DateOnly(2021, 1, 1)).X);
#endif
}

[Collection("SqlVariantTests")]
public sealed class SystemSqlClientSqlVariantTests : SqlVariantTests<SystemSqlClientProvider> { }
#if MSSQLCLIENT
[Collection("SqlVariantTests")]
public sealed class MicrosoftSqlClientSqlVariantTests : SqlVariantTests<MicrosoftSqlClientProvider> { }
#endif

public abstract class SqlVariantTests<TProvider> : TestBase<TProvider> where TProvider : DatabaseProvider
{
    private class VariantRow
    {
        public bool AsBool { get; set; }
        public bool? AsNullableBool { get; set; }
        public long AsLong { get; set; }
        public string? AsString { get; set; }
        public Guid AsGuid { get; set; }
    }

    [Fact] // #2234
    public void SqlVariantColumns_CoerceIntoTypedMembers()
    {
        var guid = Guid.NewGuid();
        var row = connection.QuerySingle<VariantRow>("""
            select cast(1 as sql_variant) as [AsBool],
                   cast(0 as sql_variant) as [AsNullableBool],
                   cast(42 as sql_variant) as [AsLong],
                   cast(42 as sql_variant) as [AsString],
                   cast(@guid as sql_variant) as [AsGuid]
            """, new { guid });
        Assert.True(row.AsBool);
        Assert.False(row.AsNullableBool);
        Assert.Equal(42L, row.AsLong);
        Assert.Equal("42", row.AsString);
        Assert.Equal(guid, row.AsGuid);
    }

    private class ServerPropertyRow
    {
        public bool IsIntegratedSecurityOnly { get; set; }
    }

    [Fact] // #2234: the original report - SERVERPROPERTY returns sql_variant
    public void ServerProperty_IntoBoolMember()
    {
        var row = connection.QuerySingle<ServerPropertyRow>(
            "select SERVERPROPERTY('IsIntegratedSecurityOnly') as [IsIntegratedSecurityOnly]");
        // any value is fine; pre-fix this threw InvalidCastException
        _ = row.IsIntegratedSecurityOnly;
    }
}
