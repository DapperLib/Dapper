using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using Xunit;

// the in-memory ADO fakes below intentionally use non-null signatures; base ADO nullability
// annotations vary across the net481/net8.0/net10.0 target frameworks
#pragma warning disable CS8765

namespace Dapper.Tests
{
    [Collection(NonParallelDefinition.Name)]
    public sealed class ListParameterNameCollisionTests : SqliteTypeTestBase
    {
        [FactSqlite]
        public void Issue898_CollidingListParameterNames_AnonymousObject()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Id
FROM (SELECT 1 AS Id UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL SELECT 5) v
WHERE v.Id IN @p1 OR v.Id IN @p11
ORDER BY v.Id";

            var result = connection.Query<int>(sql, new
            {
                p1 = new[] { 1, 2 },
                p11 = new[] { 3, 4 },
            }).ToList();

            Assert.Equal(new[] { 1, 2, 3, 4 }, result);
        }

        [FactSqlite]
        public void Issue898_CollidingListParameterNames_CaseInsensitive()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Id
FROM (SELECT 1 AS Id UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4) v
WHERE v.Id IN @p1 OR v.Id IN @P11
ORDER BY v.Id";

            var result = connection.Query<int>(sql, new
            {
                p1 = new[] { 1, 2 },
                P11 = new[] { 3, 4 },
            }).ToList();

            Assert.Equal(new[] { 1, 2, 3, 4 }, result);
        }

        [FactSqlite]
        public void Issue898_CollidingListAndScalarParameter_AnonymousObject()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Id
FROM (SELECT 1 AS Id UNION ALL SELECT 2 UNION ALL SELECT 99) v
WHERE v.Id IN @p1 OR v.Id = @p11
ORDER BY v.Id";

            var result = connection.Query<int>(sql, new
            {
                p1 = new[] { 1, 2 },
                p11 = 99,
            }).ToList();

            Assert.Equal(new[] { 1, 2, 99 }, result);
        }

        [FactSqlite]
        public void Issue898_CollidingListAndScalarParameter_DynamicParameters_ListFirst()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Id
FROM (SELECT 1 AS Id UNION ALL SELECT 2 UNION ALL SELECT 99) v
WHERE v.Id IN @p1 OR v.Id = @p11
ORDER BY v.Id";

            var p = new DynamicParameters();
            p.Add("p1", new[] { 1, 2 });
            p.Add("p11", 99);

            var result = connection.Query<int>(sql, p).ToList();
            Assert.Equal(new[] { 1, 2, 99 }, result);
        }

        [FactSqlite]
        public void Issue898_CollidingListAndScalarParameter_DynamicParameters_ScalarFirst()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Id
FROM (SELECT 1 AS Id UNION ALL SELECT 2 UNION ALL SELECT 99) v
WHERE v.Id IN @p1 OR v.Id = @p11
ORDER BY v.Id";

            var p = new DynamicParameters();
            p.Add("p11", 99);
            p.Add("p1", new[] { 1, 2 });

            var result = connection.Query<int>(sql, p).ToList();
            Assert.Equal(new[] { 1, 2, 99 }, result);
        }

        [FactSqlite]
        public void Issue898_DynamicParameters_UnusedCollidingParameter_DoesNotOverwriteListValue()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Id
FROM (SELECT 1 AS Id UNION ALL SELECT 2 UNION ALL SELECT 99) v
WHERE v.Id IN @p1
ORDER BY v.Id";

            var p = new DynamicParameters();
            p.Add("p1", new[] { 1, 2 });
            p.Add("p11", 99); // not referenced in SQL, but still added to command.Parameters

            var result = connection.Query<int>(sql, p).ToList();
            Assert.Equal(new[] { 1, 2 }, result);
        }

        [FactSqlite]
        public void Issue898_DynamicParameters_LiteralOnlyCollidingParameter_DoesNotOverwriteListValue()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Id + {=p11}
FROM (SELECT 1 AS Id UNION ALL SELECT 2 UNION ALL SELECT 100) v
WHERE v.Id IN @p1
ORDER BY v.Id";

            var p = new DynamicParameters();
            p.Add("p1", new[] { 1, 2 });
            p.Add("p11", 10); // referenced only as literal token {=p11}, not as @p11

            var result = connection.Query<int>(sql, p).ToList();
            Assert.Equal(new[] { 11, 12 }, result);
        }

        [FactSqlite]
        public void Issue898_TripleChainAndUnderscoreFallback()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Id
FROM (
    SELECT 1 AS Id UNION ALL SELECT 2 UNION ALL SELECT 3
    UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6
    UNION ALL SELECT 7 UNION ALL SELECT 8
) v
WHERE v.Id IN @p1 OR v.Id IN @p11 OR v.Id IN @p111 OR v.Id = @p1_1
ORDER BY v.Id";

            var result = connection.Query<int>(sql, new
            {
                p1 = new[] { 1, 2 },
                p11 = new[] { 3, 4 },
                p111 = new[] { 5, 6 },
                p1_1 = 7,
            }).ToList();

            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, result);
        }

        [FactSqlite]
        public void Issue898_LongerListAddedFirst_SecondaryNumericCollision()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Id
FROM (
    SELECT 1 AS Id UNION ALL SELECT 11 UNION ALL SELECT 100 UNION ALL SELECT 101
) v
WHERE v.Id IN @p1 OR v.Id IN @p11
ORDER BY v.Id";

            // p11 is added first (expands to @p111, @p112); then p1 has 12 items whose 11th item
            // would naively be @p111, colliding with p11's first expanded parameter.
            var p = new DynamicParameters();
            p.Add("p11", new[] { 100, 101 });
            p.Add("p1", Enumerable.Range(1, 12));

            var result = connection.Query<int>(sql, p).ToList();
            Assert.Equal(new[] { 1, 11, 100, 101 }, result);
        }

        [FactSqlite]
        public void Issue898_CollidingWithEmptyList()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Id
FROM (SELECT 1 AS Id UNION ALL SELECT 2 UNION ALL SELECT 3) v
WHERE v.Id IN @p1 OR v.Id IN @p11
ORDER BY v.Id";

            var result = connection.Query<int>(sql, new
            {
                p1 = new[] { 1, 2 },
                p11 = Array.Empty<int>(),
            }).ToList();

            Assert.Equal(new[] { 1, 2 }, result);
        }

        [FactSqlite]
        public void Issue898_CollidingDbStringLists()
        {
            using var connection = GetSQLiteConnection();
            const string sql = @"
SELECT v.Val
FROM (SELECT 'a' AS Val UNION ALL SELECT 'b' UNION ALL SELECT 'c' UNION ALL SELECT 'd') v
WHERE v.Val IN @p1 OR v.Val IN @p11
ORDER BY v.Val";

            var result = connection.Query<string>(sql, new
            {
                p1 = new[] { new DbString { Value = "a" }, new DbString { Value = "b" } },
                p11 = new[] { new DbString { Value = "c" }, new DbString { Value = "d" } },
            }).ToList();

            Assert.Equal(new[] { "a", "b", "c", "d" }, result);
        }

        [FactSqlite]
        public void Issue898_PadListExpansions_DoesNotCollideWithScalar()
        {
            bool oldVal = SqlMapper.Settings.PadListExpansions;
            try
            {
                SqlMapper.Settings.PadListExpansions = true;
                using var connection = GetSQLiteConnection();
                const string sql = @"
SELECT v.Id
FROM (SELECT 1 AS Id UNION ALL SELECT 6 UNION ALL SELECT 99) v
WHERE v.Id IN @p1 OR v.Id = @p110
ORDER BY v.Id";

                // 6 items get padded to 10 (@p11..@p110), which would collide with @p110
                var result = connection.Query<int>(sql, new
                {
                    p1 = new[] { 1, 2, 3, 4, 5, 6 },
                    p110 = 99,
                }).ToList();

                Assert.Equal(new[] { 1, 6, 99 }, result);
            }
            finally
            {
                SqlMapper.Settings.PadListExpansions = oldVal;
            }
        }

        [FactSqlite]
        public void Issue898_SinglePassEnumerable_NotDoubleEnumerated()
        {
            using var connection = GetSQLiteConnection();
            int enumerations = 0;
            IEnumerable<int> OneShot()
            {
                enumerations++;
                yield return 1;
                yield return 2;
            }

            const string sql = @"
SELECT v.Id
FROM (SELECT 1 AS Id UNION ALL SELECT 2 UNION ALL SELECT 3) v
WHERE v.Id IN @p1 OR v.Id IN @p11
ORDER BY v.Id";

            var result = connection.Query<int>(sql, new
            {
                p1 = OneShot(),
                p11 = new[] { 3 },
            }).ToList();

            Assert.Equal(1, enumerations);
            Assert.Equal(new[] { 1, 2, 3 }, result);
        }

        [Fact]
        public void Issue898_NonCollidingNames_PreserveExistingExpandedNames()
        {
            using var conn = new FakeConnection();
            conn.Query<int>(
                "SELECT 1 FROM t WHERE Id IN @p1 OR Id IN @p2",
                new { p1 = new[] { 1, 2 }, p2 = new[] { 3, 4 } });

            Assert.Equal("SELECT 1 FROM t WHERE Id IN (@p11,@p12) OR Id IN (@p21,@p22)", conn.LastCommandText);
            Assert.Equal(new[] { "p11", "p12", "p21", "p22" }, conn.LastParameters.Select(p => p.Name).ToArray());
            Assert.Equal(new object?[] { 1, 2, 3, 4 }, conn.LastParameters.Select(p => p.Value).ToArray());
        }

        [Fact]
        public void Issue898_SecondaryCollision_UsesBoundedCounterSuffix()
        {
            using var conn = new FakeConnection();
            conn.Query<int>(
                "SELECT 1 FROM t WHERE A IN @p1 OR B IN @p11 OR C = @p1_1 OR D = @p1_1_1",
                new { p1 = new[] { 1, 2 }, p11 = new[] { 3, 4 }, p1_1 = 5, p1_1_1 = 6 });

            Assert.Equal(
                "SELECT 1 FROM t WHERE A IN (@p1_2_1,@p1_2_2) OR B IN (@p111,@p112) OR C = @p1_1 OR D = @p1_1_1",
                conn.LastCommandText);
            Assert.Equal(
                new[] { "p1_2_1", "p1_2_2", "p111", "p112", "p1_1", "p1_1_1" },
                conn.LastParameters.Select(p => p.Name).ToArray());
            Assert.Equal(
                new object?[] { 1, 2, 3, 4, 5, 6 },
                conn.LastParameters.Select(p => p.Value).ToArray());
        }

        [Fact]
        public void Issue898_RepeatedListReference_ReusesSameNonCollidingParameters()
        {
            using var conn = new FakeConnection();
            conn.Query<int>(
                "SELECT 1 FROM t WHERE (A IN @p1 OR B IN @p1) AND C IN @p11",
                new { p1 = new[] { 1, 2 }, p11 = new[] { 3, 4 } });

            Assert.Equal(
                "SELECT 1 FROM t WHERE (A IN (@p1_1,@p1_2) OR B IN (@p1_1,@p1_2)) AND C IN (@p111,@p112)",
                conn.LastCommandText);
            Assert.Equal(new[] { "p1_1", "p1_2", "p111", "p112" }, conn.LastParameters.Select(p => p.Name).ToArray());
            Assert.Equal(new object?[] { 1, 2, 3, 4 }, conn.LastParameters.Select(p => p.Value).ToArray());
        }

        [Fact]
        public void Issue898_ConservativeFallback_WhenNumericSuffixExistsBeyondListLength()
        {
            using var conn = new FakeConnection();
            conn.Query<int>(
                "SELECT 1 FROM t WHERE Id IN @id OR OtherId = @id2",
                new { id = new[] { 1 }, id2 = 2 });

            Assert.Equal("SELECT 1 FROM t WHERE Id IN (@id_1) OR OtherId = @id2", conn.LastCommandText);
            Assert.Equal(new[] { "id_1", "id2" }, conn.LastParameters.Select(p => p.Name).ToArray());
            Assert.Equal(new object?[] { 1, 2 }, conn.LastParameters.Select(p => p.Value).ToArray());
        }

        [Fact]
        public void Issue898_OptimizeForUnknownHint_UsesNonCollidingNames()
        {
            using var conn = new FakeConnection();
            conn.Query<int>(
                "SELECT 1 FROM t WHERE Id IN @p1 OR Id IN @p11 OPTION (OPTIMIZE FOR (@p1 UNKNOWN, @p11 UNKNOWN))",
                new { p1 = new[] { 1, 2 }, p11 = new[] { 3, 4 } });

            Assert.Equal(
                "SELECT 1 FROM t WHERE Id IN (@p1_1,@p1_2) OR Id IN (@p111,@p112) OPTION (OPTIMIZE FOR (@p1_1 UNKNOWN,@p1_2 UNKNOWN, @p111 UNKNOWN,@p112 UNKNOWN))",
                conn.LastCommandText);
            Assert.Equal(new[] { "p1_1", "p1_2", "p111", "p112" }, conn.LastParameters.Select(p => p.Name).ToArray());
            Assert.Equal(new object?[] { 1, 2, 3, 4 }, conn.LastParameters.Select(p => p.Value).ToArray());
        }

        [Fact]
        public void Issue898_PseudoPositional_CollidingListNames()
        {
            using var conn = new FakeConnection();
            conn.Query<int>(
                "SELECT 1 FROM t WHERE Id IN ?p1? OR Id IN ?p11?",
                new { p1 = new[] { 1, 2 }, p11 = new[] { 3, 4 } });

            Assert.Equal("SELECT 1 FROM t WHERE Id IN (?,?) OR Id IN (?,?)", conn.LastCommandText);
            Assert.Equal(new object?[] { 1, 2, 3, 4 }, conn.LastParameters.Select(p => p.Value).ToArray());
        }

        [Fact]
        public void Issue898_StringSplitInteraction_CollidingListNames()
        {
            int oldVal = SqlMapper.Settings.InListStringSplitCount;
            try
            {
                SqlMapper.Settings.InListStringSplitCount = 3;
                using var conn = new FakeConnection();
                conn.Query<int>(
                    "SELECT 1 FROM t WHERE Id IN @p1 OR Id IN @p11",
                    new { p1 = new[] { 1, 2 }, p11 = new[] { 3, 4, 5 } });

                Assert.Equal(
                    "SELECT 1 FROM t WHERE Id IN (@p1_1,@p1_2) OR Id IN (select cast([value] as int) from string_split(@p11,','))",
                    conn.LastCommandText);
                Assert.Equal(new[] { "p1_1", "p1_2", "p11" }, conn.LastParameters.Select(p => p.Name).ToArray());
                Assert.Equal(new object?[] { 1, 2, "3,4,5" }, conn.LastParameters.Select(p => p.Value).ToArray());
            }
            finally
            {
                SqlMapper.Settings.InListStringSplitCount = oldVal;
            }
        }

        private sealed class FakeConnection : DbConnection
        {
            public string? LastCommandText { get; private set; }
            public (string Name, object? Value)[] LastParameters { get; private set; } = Array.Empty<(string, object?)>();

            internal void Executed(string commandText, (string Name, object? Value)[] parameters)
            {
                LastCommandText = commandText;
                LastParameters = parameters;
            }

            public override string ConnectionString { get; set; } = "fake-list-collision";
            public override string Database => "fake";
            public override string DataSource => "fake";
            public override string ServerVersion => "1.0";
            public override ConnectionState State => ConnectionState.Open;
            public override void ChangeDatabase(string databaseName) { }
            public override void Close() { }
            public override void Open() { }
            protected override DbTransaction BeginDbTransaction(IsolationLevel il) => throw new NotSupportedException();
            protected override DbCommand CreateDbCommand() => new FakeCommand(this);
        }

        private sealed class FakeCommand : DbCommand
        {
            private readonly FakeConnection _conn;
            private readonly FakeParameterCollection _params = new();
            public FakeCommand(FakeConnection conn) { _conn = conn; DbConnection = conn; }
            public override string CommandText { get; set; } = "";
            public override int CommandTimeout { get; set; }
            public override CommandType CommandType { get; set; }
            public override bool DesignTimeVisible { get; set; }
            public override UpdateRowSource UpdatedRowSource { get; set; }
            protected override DbConnection? DbConnection { get; set; }
            protected override DbParameterCollection DbParameterCollection => _params;
            protected override DbTransaction? DbTransaction { get; set; }
            public override void Cancel() { }
            public override int ExecuteNonQuery() => 0;
            public override object? ExecuteScalar() => null;
            public override void Prepare() { }
            protected override DbParameter CreateDbParameter() => new FakeParameter();
            protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
            {
                _conn.Executed(
                    CommandText,
                    _params.Cast<DbParameter>().Select(p => (p.ParameterName, p.Value)).ToArray());
                return new EmptyReader();
            }
        }

        private sealed class FakeParameter : DbParameter
        {
            public override DbType DbType { get; set; }
            public override ParameterDirection Direction { get; set; } = ParameterDirection.Input;
            public override bool IsNullable { get; set; }
            public override string ParameterName { get; set; } = "";
            public override string SourceColumn { get; set; } = "";
            public override object? Value { get; set; }
            public override bool SourceColumnNullMapping { get; set; }
            public override int Size { get; set; }
            public override void ResetDbType() { }
        }

        private sealed class FakeParameterCollection : DbParameterCollection
        {
            private readonly List<object> _list = new();
            public override int Count => _list.Count;
            public override object SyncRoot { get; } = new();
            public override int Add(object value) { _list.Add(value); return _list.Count - 1; }
            public override void AddRange(Array values) { foreach (var v in values) _list.Add(v); }
            public override void Clear() => _list.Clear();
            public override bool Contains(object value) => _list.Contains(value);
            public override bool Contains(string value) => _list.Any(p => ((DbParameter)p).ParameterName == value);
            public override void CopyTo(Array array, int index) => ((ICollection)_list).CopyTo(array, index);
            public override IEnumerator GetEnumerator() => _list.GetEnumerator();
            public override int IndexOf(object value) => _list.IndexOf(value);
            public override int IndexOf(string parameterName) => _list.FindIndex(p => ((DbParameter)p).ParameterName == parameterName);
            public override void Insert(int index, object value) => _list.Insert(index, value);
            public override void Remove(object value) => _list.Remove(value);
            public override void RemoveAt(int index) => _list.RemoveAt(index);
            public override void RemoveAt(string parameterName) { var i = IndexOf(parameterName); if (i >= 0) _list.RemoveAt(i); }
            protected override DbParameter GetParameter(int index) => (DbParameter)_list[index];
            protected override DbParameter GetParameter(string parameterName) => (DbParameter)_list[IndexOf(parameterName)];
            protected override void SetParameter(int index, DbParameter value) => _list[index] = value;
            protected override void SetParameter(string parameterName, DbParameter value) => _list[IndexOf(parameterName)] = value;
        }

        private sealed class EmptyReader : DbDataReader
        {
            public override int FieldCount => 1;
            public override bool HasRows => false;
            public override bool IsClosed => false;
            public override int RecordsAffected => 0;
            public override int Depth => 0;
            public override object this[int ordinal] => throw new NotSupportedException();
            public override object this[string name] => throw new NotSupportedException();
            public override bool Read() => false;
            public override bool NextResult() => false;
            public override string GetName(int ordinal) => "Id";
            public override Type GetFieldType(int ordinal) => typeof(int);
            public override string GetDataTypeName(int ordinal) => "int";
            public override int GetOrdinal(string name) => 0;
            public override bool IsDBNull(int ordinal) => true;
            public override object GetValue(int ordinal) => throw new NotSupportedException();
            public override int GetValues(object[] values) => 0;
            public override bool GetBoolean(int ordinal) => throw new NotSupportedException();
            public override byte GetByte(int ordinal) => throw new NotSupportedException();
            public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => 0;
            public override char GetChar(int ordinal) => throw new NotSupportedException();
            public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => 0;
            public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();
            public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();
            public override double GetDouble(int ordinal) => throw new NotSupportedException();
            public override float GetFloat(int ordinal) => throw new NotSupportedException();
            public override Guid GetGuid(int ordinal) => throw new NotSupportedException();
            public override short GetInt16(int ordinal) => throw new NotSupportedException();
            public override int GetInt32(int ordinal) => throw new NotSupportedException();
            public override long GetInt64(int ordinal) => throw new NotSupportedException();
            public override string GetString(int ordinal) => throw new NotSupportedException();
            public override IEnumerator GetEnumerator() => Array.Empty<object>().GetEnumerator();
        }
    }
}
