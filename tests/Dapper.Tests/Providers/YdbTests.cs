#if !NETFRAMEWORK // Ydb.Sdk requires .NET
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Ydb.Sdk.Ado;

namespace Dapper.Tests
{
    /// <summary>
    /// If Docker Desktop is installed, run the following command to start a container suitable for the tests.
    /// <code>
    /// docker run -d -p 2136:2136 -h localhost --name Dapper.Tests.YDB ydbplatform/local-ydb:latest
    /// </code>
    /// </summary>
    public class YdbProvider : DatabaseProvider
    {
        public override DbProviderFactory Factory => YdbProviderFactory.Instance;
        public override string GetConnectionString() =>
            GetConnectionString("YdbConnectionString", "Host=localhost;Port=2136;Database=/local");
    }

    [Collection(NonParallelDefinition.Name)] // because it changes the type map
    public class YdbTests : TestBase<YdbProvider>
    {
        private const string Items = "(select 1 as id, 'foo'u as name union all select 2 as id, 'bar'u as name union all select 3 as id, 'baz'u as name)";

        private static IEnumerable<T> ToShape<T>(string shape, params T[] values) => shape switch
        {
            "array" => values,
            "list" => values.ToList(),
            "hashset" => new HashSet<T>(values),
            "linq" => values.Select(value => value),
            "collection" => new UntypedCollection<T>(values),
            _ => throw new ArgumentOutOfRangeException(nameof(shape))
        };

        private sealed class UntypedCollection<T>(T[] values) : ArrayList(values), IEnumerable<T> // an IList, but not an IList<T>
        {
            IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)ToArray(typeof(T))).GetEnumerator();
        }

        public static IEnumerable<object[]> InListCases()
        {
            foreach (string shape in new[] { "array", "list", "hashset", "linq", "collection" })
            foreach (bool dynamicParameters in new[] { false, true })
            foreach (bool async in new[] { false, true })
                yield return new object[] { shape, dynamicParameters, async };
        }

        [TheoryYdb]
        [MemberData(nameof(InListCases))]
        public async Task InList(string shape, bool dynamicParameters, bool async)
        {
            using var conn = Provider.GetOpenConnection();
            var ids = ToShape(shape, 1, 3, 5);
            var names = ToShape(shape, "foo", "bar", "baz");
            object parameters;
            if (dynamicParameters)
            {
                var bag = new DynamicParameters();
                bag.Add("ids", ids);
                bag.Add("names", names);
                parameters = bag;
            }
            else parameters = new { ids, names };
            const string sql = $"select id from {Items} where id in @ids and name in @names order by id";
            var rows = async ? await conn.QueryAsync<int>(sql, parameters) : conn.Query<int>(sql, parameters);
            Assert.Equal(new[] { 1, 3 }, rows);
        }

        [TheoryYdb]
        [InlineData("array")]
        [InlineData("list")]
        [InlineData("hashset")]
        [InlineData("linq")]
        public void ListIsSentAsSingleParameter(string shape)
        {
            using var conn = Provider.GetOpenConnection();
            // not valid if the list is expanded to (@ids1, @ids2, @ids3)
            Assert.Equal(3, conn.QuerySingle<int>("select ListLength(@ids)", new { ids = ToShape(shape, 1, 3, 5) }));
        }

        [TheoryYdb]
        [InlineData("array")]
        [InlineData("list")]
        [InlineData("hashset")]
        [InlineData("linq")]
        public void EmptyList(string shape)
        {
            using var conn = Provider.GetOpenConnection();
            var ids = ToShape<int>(shape);
            Assert.Empty(conn.Query<int>($"select id from {Items} where id in @ids", new { ids }));
            Assert.Equal(3, conn.Query<int>($"select id from {Items} where id not in @ids", new { ids }).Count());
        }

        [TheoryYdb]
        [InlineData("list")]
        [InlineData("hashset")]
        [InlineData("linq")]
        public void ByteListIsNotSentAsBinary(string shape) // an actual byte[] is a binary value
        {
            using var conn = Provider.GetOpenConnection();
            const string sql = $"select id from {Items} where id in @ids order by id";
            Assert.Equal(new[] { 1, 3 }, conn.Query<int>(sql, new { ids = ToShape<byte>(shape, 1, 3) }));
            Assert.Equal(new[] { 1, 3 }, conn.Query<int>(sql, new { ids = ToShape(shape, ByteItemId.First, ByteItemId.Third) }));
        }

        private enum ByteItemId : byte
        {
            First = 1,
            Third = 3
        }

        private enum ItemId : short
        {
            First = 1,
            Third = 3
        }

        [TheoryYdb]
        [InlineData("array")]
        [InlineData("list")]
        [InlineData("hashset")]
        [InlineData("linq")]
        public void EnumList(string shape)
        {
            using var conn = Provider.GetOpenConnection();
            const string sql = $"select id from {Items} where id in @ids order by id";
            Assert.Equal(new[] { 1, 3 }, conn.Query<int>(sql, new { ids = ToShape(shape, ItemId.First, ItemId.Third) }));

            var nullable = ToShape<ItemId?>(shape, ItemId.First, null, ItemId.Third);
            Assert.Equal(new[] { 1, 3 }, conn.Query<int>(sql, new { ids = nullable }));
            Assert.Equal(3, conn.QuerySingle<int>("select ListLength(@ids)", new { ids = nullable })); // the null is kept
        }

        private readonly struct WrappedId(int value)
        {
            public int Value { get; } = value;
        }

        private sealed class WrappedIdHandler : SqlMapper.TypeHandler<WrappedId>
        {
            public override WrappedId Parse(object value) => new((int)value);

            public override void SetValue(IDbDataParameter parameter, WrappedId value)
            {
                parameter.DbType = DbType.Int32;
                parameter.Value = value.Value;
            }
        }

        [FactYdb]
        public void ItemsThatCannotBeSentAsTypedListAreExpanded()
        {
            SqlMapper.AddTypeHandler(new WrappedIdHandler());
            using var conn = Provider.GetOpenConnection();
            const string sql = $"select id from {Items} where id in @ids order by id";
            Assert.Equal(new[] { 1, 3 }, conn.Query<int>(sql, new { ids = new[] { new WrappedId(1), new WrappedId(3) } }));
            Assert.Equal(new[] { 1, 3 }, conn.Query<int>(sql, new { ids = new object[] { 1, 3 } }));
        }

        [FactYdb]
        public void ItemsWithCustomTypeMapAreExpanded()
        {
            using var conn = Provider.GetOpenConnection();
            SqlMapper.AddTypeMap(typeof(DateTime), DbType.Date);
            try
            {
                // matches only if the time is dropped, as requested by the type map
                var days = new[] { new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc) };
                Assert.Equal(3, conn.Query<int>($"select id from {Items} where Date('2020-01-02') in @days", new { days }).Count());
            }
            finally
            {
                SqlMapper.AddTypeMap(typeof(DateTime), (DbType)(-2)); // the default: do not set
            }
        }

        public class TheoryYdbAttribute : TheoryAttribute
        {
            public TheoryYdbAttribute() => Skip = new FactYdbAttribute().Skip;
        }

        [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
        public class FactYdbAttribute : FactAttribute
        {
            public override string? Skip
            {
                get { return unavailable ?? base.Skip; }
                set { base.Skip = value; }
            }

            private static readonly string? unavailable;

            static FactYdbAttribute()
            {
                try
                {
                    using (DatabaseProvider<YdbProvider>.Instance.GetOpenConnection()) { /* just trying to see if it works */ }
                }
                catch (Exception ex)
                {
                    unavailable = $"YDB is unavailable: {ex.Message}";
                }
            }
        }
    }
}
#endif
