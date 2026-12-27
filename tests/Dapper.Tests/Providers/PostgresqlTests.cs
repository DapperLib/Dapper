using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Dapper.Tests
{
    /// <summary>
    /// If Docker Desktop is installed, run the following command to start a container suitable for the tests.
    /// <code>
    /// docker run -d -p 5432:5432 --name Dapper.Tests.PostgreSQL -e POSTGRES_DB=dappertest -e POSTGRES_USER=dappertest -e POSTGRES_PASSWORD=dapperpass postgres
    /// </code>
    /// </summary>
    public class PostgresProvider : DatabaseProvider
    {
        public override DbProviderFactory Factory => Npgsql.NpgsqlFactory.Instance;
        public override string GetConnectionString() =>
            GetConnectionString("PostgesConnectionString", "Server=localhost;Port=5432;User Id=dappertest;Password=dapperpass;Database=dappertest");
    }
    public class PostgresqlTests : TestBase<PostgresProvider>
    {
        public static IEnumerable<object[]> DbStringListCases()
        {
            foreach (int shape in new[] { 0, 1, 2 })
            foreach (bool dynamicParameters in new[] { false, true })
            foreach (bool async in new[] { false, true })
                yield return new object[] { shape, dynamicParameters, async };
        }

        [TheoryPostgresql]
        [MemberData(nameof(DbStringListCases))]
        public async Task Issue1193_DbStringListsExpandForArrayProviders(int shape, bool dynamicParameters, bool async)
        {
            using var conn = GetOpenNpgsqlConnection();
            var values = new[]
            {
                new DbString { Value = "foo", IsAnsi = true, IsFixedLength = true, Length = 3 },
                new DbString { Value = "bar", Length = 9 }
            };
            IEnumerable<DbString> ids = shape switch
            {
                1 => values.ToList(),
                2 => values.Select(value => value),
                _ => values
            };
            object parameters;
            if (dynamicParameters)
            {
                var bag = new DynamicParameters();
                bag.Add("ids", ids);
                parameters = bag;
            }
            else parameters = new { ids };
            const string sql = "select count(*) from (values ('foo'),('bar'),('baz')) t(id) where id in @ids";
            long count = async ? await conn.QuerySingleAsync<long>(sql, parameters) : conn.QuerySingle<long>(sql, parameters);
            Assert.Equal(2L, count);
        }

        [TheoryPostgresql]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task Issue1193_EmptyAndNullDbStringValues(bool empty, bool async)
        {
            using var conn = GetOpenNpgsqlConnection();
            var ids = empty ? Array.Empty<DbString>() : new[]
            {
                new DbString { Value = "foo", IsAnsi = true },
                new DbString { Value = null }
            };
            const string sql = "select count(*) from (values ('foo'),('bar')) t(id) where id in @ids";
            long count = async ? await conn.QuerySingleAsync<long>(sql, new { ids })
                : conn.QuerySingle<long>(sql, new { ids });
            Assert.Equal(empty ? 0L : 1L, count);
        }

        [TheoryPostgresql]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Issue1193_NativeArraysStillUseAny(bool async)
        {
            using var conn = GetOpenNpgsqlConnection();
            var parameters = new { strings = new[] { "foo", "bar" }, numbers = new List<int> { 1, 2 } };
            const string sql = "select count(*) from (values ('foo',1),('bar',2),('baz',3)) t(name,id) where name = ANY(@strings) and id = ANY(@numbers)";
            long count = async ? await conn.QuerySingleAsync<long>(sql, parameters) : conn.QuerySingle<long>(sql, parameters);
            Assert.Equal(2L, count);
        }

        private sealed class TextListItem(string value) : SqlMapper.ICustomQueryParameter
        {
            public void AddParameter(IDbCommand command, string name)
            {
                var p = command.CreateParameter();
                p.ParameterName = name;
                p.DbType = DbType.String;
                p.Value = value;
                command.Parameters.Add(p);
            }
        }

        [FactPostgresql]
        public void CustomQueryParameterListsExpandForArrayProviders()
        {
            using var conn = GetOpenNpgsqlConnection();
            var ids = new[] { new TextListItem("foo"), new TextListItem("bar") };
            const string sql = "select count(*) from (values ('foo'),('bar'),('baz')) t(id) where id in @ids";
            Assert.Equal(2L, conn.QuerySingle<long>(sql, new { ids }));
        }

        public class TheoryPostgresqlAttribute : TheoryAttribute
        {
            public TheoryPostgresqlAttribute() => Skip = new FactPostgresqlAttribute().Skip;
        }

        private Npgsql.NpgsqlConnection GetOpenNpgsqlConnection() => (Npgsql.NpgsqlConnection)Provider.GetOpenConnection();

        [Theory] // #1299
        [InlineData("select @Id::text", "Id")]
        [InlineData("select (@Id)::integer", "Id")]
        [InlineData("select cast(@Id as text)", "Id")]
        [InlineData("select :Text", "Text")]
        public void PostgresCastParameterFiltering(string sql, string expectedName)
        {
            using var conn = new Npgsql.NpgsqlConnection();
            using var command = conn.CreateCommand();
            command.CommandText = sql;
            SqlMapper.IDynamicParameters args = new DynamicParameters(new { Id = 42, Text = "value" });
            var identity = new SqlMapper.Identity(sql, CommandType.Text, conn, typeof(string), null);

            args.AddParameters(command, identity);

            Assert.Equal(new[] { expectedName }, command.Parameters.Select(p => p.ParameterName));
        }

        private class Cat
        {
            public int Id { get; set; }
            public string? Breed { get; set; }
            public string? Name { get; set; }
        }

        private readonly Cat[] Cats =
        {
            new Cat() { Breed = "Abyssinian", Name="KACTUS"},
            new Cat() { Breed = "Aegean cat", Name="KADAFFI"},
            new Cat() { Breed = "American Bobtail", Name="KANJI"},
            new Cat() { Breed = "Balinese", Name="MACARONI"},
            new Cat() { Breed = "Bombay", Name="MACAULAY"},
            new Cat() { Breed = "Burmese", Name="MACBETH"},
            new Cat() { Breed = "Chartreux", Name="MACGYVER"},
            new Cat() { Breed = "German Rex", Name="MACKENZIE"},
            new Cat() { Breed = "Javanese", Name="MADISON"},
            new Cat() { Breed = "Persian", Name="MAGNA"}
        };

#if NET6_0_OR_GREATER
        [FactPostgresql] // #2226: Npgsql 10 boxes DateOnly/TimeOnly for date/time columns;
        // both spellings of a date read must work regardless of which box arrives
        public void DateOnlyDateTimeInterchange()
        {
            using var conn = GetOpenNpgsqlConnection();
            Assert.Equal(new DateTime(2021, 1, 1), conn.QuerySingle<DateTime>("select '2021-01-01'::date"));
            Assert.Equal(new DateTime(2021, 1, 1), conn.QuerySingle<DateTime?>("select '2021-01-01'::date"));
            Assert.Equal(new DateOnly(2021, 1, 1), conn.QuerySingle<DateOnly>("select '2021-01-01'::date"));
            Assert.Equal(new TimeOnly(3, 3, 3), conn.QuerySingle<TimeOnly>("select '03:03:03'::time"));

            var row = conn.QuerySingle<DateReadings>(
                "select '2021-01-01'::date as \"AsDateTime\", '2021-01-01'::date as \"AsDateOnly\", '2021-01-01'::date as \"AsNullableDateTime\"");
            Assert.Equal(new DateTime(2021, 1, 1), row.AsDateTime);
            Assert.Equal(new DateOnly(2021, 1, 1), row.AsDateOnly);
            Assert.Equal(new DateTime(2021, 1, 1), row.AsNullableDateTime);
        }

        private class DateReadings
        {
            public DateTime AsDateTime { get; set; }
            public DateOnly AsDateOnly { get; set; }
            public DateTime? AsNullableDateTime { get; set; }
        }
#endif

        [FactPostgresql]
        public void TestPostgresqlArrayParameters()
        {
            using var conn = GetOpenNpgsqlConnection();

            var transaction = conn.BeginTransaction();
            conn.Execute("create table tcat ( id serial not null, breed character varying(20) not null, name character varying (20) not null);");
            conn.Execute("insert into tcat(breed, name) values(:Breed, :Name) ", Cats);

            var r = conn.Query<Cat>("select * from tcat where id=any(:catids)", new { catids = new[] { 1, 3, 5 } });
            Assert.Equal(3, r.Count());
            Assert.Equal(1, r.Count(c => c.Id == 1));
            Assert.Equal(1, r.Count(c => c.Id == 3));
            Assert.Equal(1, r.Count(c => c.Id == 5));
            transaction.Rollback();
        }

        [FactPostgresql]
        public void TestPostgresqlListParameters()
        {
            using var conn = GetOpenNpgsqlConnection();

            var transaction = conn.BeginTransaction();
            conn.Execute("create table tcat ( id serial not null, breed character varying(20) not null, name character varying (20) not null);");
            conn.Execute("insert into tcat(breed, name) values(:Breed, :Name) ", new List<Cat>(Cats));

            var r = conn.Query<Cat>("select * from tcat where id=any(:catids)", new { catids = new List<int> { 1, 3, 5 } });
            Assert.Equal(3, r.Count());
            Assert.Equal(1, r.Count(c => c.Id == 1));
            Assert.Equal(1, r.Count(c => c.Id == 3));
            Assert.Equal(1, r.Count(c => c.Id == 5));
            transaction.Rollback();
        }

        private class CharTable
        {
            public int Id { get; set; }
            public char CharColumn { get; set; }
        }

        [FactPostgresql]
        public void TestPostgresqlChar()
        {
            using var conn = GetOpenNpgsqlConnection();

            var transaction = conn.BeginTransaction();
            conn.Execute("create table chartable (id serial not null, charcolumn \"char\" not null);");
            conn.Execute("insert into chartable(charcolumn) values('a');");

            var r = conn.Query<CharTable>("select * from chartable");
            Assert.Single(r);
            Assert.Equal('a', r.Single().CharColumn);
            transaction.Rollback();
        }

        [FactPostgresql]
        public void TestPostgresqlSelectArray()
        {
            using var conn = GetOpenNpgsqlConnection();

            var r = conn.Query<int[]>("select array[1,2,3]").ToList();
            Assert.Single(r);
            Assert.Equal(new[] { 1, 2, 3 }, r.Single());
        }

        private class ArrayColumnRow
        {
            public IReadOnlyList<short>? Shorts { get; set; }
            public IEnumerable<int>? Ints { get; set; }
            public int[]? Raw { get; set; }
        }

        [FactPostgresql] // #2231: Npgsql 7, 8 and 10 report array columns via GetFieldType as
        // typeof(Array), not the concrete array type; both member shapes must still bind
        public void TestPostgresqlArrayColumnToInterfaceMembers()
        {
            using var conn = GetOpenNpgsqlConnection();

            var row = conn.QuerySingle<ArrayColumnRow>(
                "select array[1,2,3]::smallint[] as \"Shorts\", array[10,20,30]::int[] as \"Ints\", array[7,8]::int[] as \"Raw\"");
            Assert.Equal(new short[] { 1, 2, 3 }, row.Shorts);
            Assert.Equal(new[] { 10, 20, 30 }, row.Ints);
            Assert.Equal(new[] { 7, 8 }, row.Raw);
        }

        [FactPostgresql]
        public void TestPostgresqlDateTimeUsage()
        {
            using var conn = GetOpenNpgsqlConnection();

            DateTime now = DateTime.UtcNow;
            DateTime? nilA = now, nilB = null;
            _ = conn.ExecuteScalar("SELECT @now, @nilA, @nilB::timestamp", new { now, nilA, nilB });
        }

        [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
        public class FactPostgresqlAttribute : FactAttribute
        {
            public override string? Skip
            {
                get { return unavailable ?? base.Skip; }
                set { base.Skip = value; }
            }

            private static readonly string? unavailable;

            static FactPostgresqlAttribute()
            {
                try
                {
                    using (DatabaseProvider<PostgresProvider>.Instance.GetOpenConnection()) { /* just trying to see if it works */ }
                }
                catch (Exception ex)
                {
                    unavailable = $"Postgresql is unavailable: {ex.Message}";
                }
            }
        }
    }
}
