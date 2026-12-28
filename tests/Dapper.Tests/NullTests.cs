using Xunit;
using System.Linq;
using System.Threading.Tasks;
namespace Dapper.Tests
{
    [Collection(NonParallelDefinition.Name)]
    public sealed class SystemSqlClientNullTests : NullTests<SystemSqlClientProvider> { }
#if MSSQLCLIENT
    [Collection(NonParallelDefinition.Name)]
    public sealed class MicrosoftSqlClientNullTests : NullTests<MicrosoftSqlClientProvider> { }
#endif

    public abstract class NullTests<TProvider> : TestBase<TProvider> where TProvider : DatabaseProvider
    {
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task Issue1717_CharMembersRespectDBNull(bool applyNulls, bool async)
        {
            bool oldSetting = SqlMapper.Settings.ApplyNullValues;
            try
            {
                SqlMapper.Settings.ApplyNullValues = applyNulls;
                SqlMapper.PurgeQueryCache();
                const string sql = "select cast(NULL as varchar(1)) as Value, cast(NULL as varchar(1)) as Initialized, cast(NULL as varchar(1)) as Optional, cast(NULL as varchar(1)) as Field";
                var row = async ? await connection.QuerySingleAsync<CharMembers>(sql) : connection.QuerySingle<CharMembers>(sql);
                Assert.Equal('\0', row.Value);
                Assert.Equal('X', row.Initialized);
                Assert.Equal('Z', row.Field);
                Assert.Equal(applyNulls ? (char?)null : 'Y', row.Optional);
            }
            finally
            {
                SqlMapper.Settings.ApplyNullValues = oldSetting;
                SqlMapper.PurgeQueryCache();
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Issue1717_CharConstructorParametersUseDefaults(bool async)
        {
            const string sql = "select cast(NULL as varchar(1)) as Value, cast(NULL as varchar(1)) as Optional";
            var row = async ? await connection.QuerySingleAsync<CharConstructor>(sql) : connection.QuerySingle<CharConstructor>(sql);
            Assert.Equal('\0', row.Value);
            Assert.Null(row.Optional);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Issue1717_NullFirstCharColumnMeansMissingChild(bool async)
        {
            const string sql = "select 1 as Id, cast(NULL as varchar(1)) as Code";
            var rows = async
                ? await connection.QueryAsync<CharParent, CharChild, CharChild>(sql, (_, child) => child, splitOn: "Code")
                : connection.Query<CharParent, CharChild, CharChild>(sql, (_, child) => child, splitOn: "Code");
            Assert.Null(rows.Single());
        }

        [Theory]
        [InlineData("")]
        [InlineData("AB")]
        public void Issue1717_InvalidNonNullCharValuesStillThrow(string value)
        {
            Assert.Throws<System.Data.DataException>(() => connection.QuerySingle<CharMembers>(
                "select @Value as Value", new { Value = value }));
        }

        private sealed class CharMembers
        {
            public char Value { get; set; }
            public char Initialized { get; set; } = 'X';
            public char? Optional { get; set; } = 'Y';
            public char Field = 'Z';
        }
        private sealed class CharConstructor(char value, char? optional)
        {
            public char Value { get; } = value;
            public char? Optional { get; } = optional;
        }
        private sealed class CharParent { public int Id { get; set; } }
        private sealed class CharChild { public char Code { get; set; } }

        [Fact]
        public void TestNullableDefault()
        {
            TestNullable(false);
        }

        [Fact]
        public void TestNullableApplyNulls()
        {
            TestNullable(true);
        }

        private void TestNullable(bool applyNulls)
        {
            bool oldSetting = SqlMapper.Settings.ApplyNullValues;
            try
            {
                SqlMapper.Settings.ApplyNullValues = applyNulls;
                SqlMapper.PurgeQueryCache();

                var data = connection.Query<NullTestClass>(@"
declare @data table(Id int not null, A int null, B int null, C varchar(20), D int null, E int null)
insert @data (Id, A, B, C, D, E) values 
	(1,null,null,null,null,null),
	(2,42,42,'abc',2,2)
select * from @data").ToDictionary(_ => _.Id);

                var obj = data[2];

                Assert.Equal(2, obj.Id);
                Assert.Equal(42, obj.A);
                Assert.Equal(42, obj.B);
                Assert.Equal("abc", obj.C);
                Assert.Equal(AnEnum.A, obj.D);
                Assert.Equal(AnEnum.A, obj.E);

                obj = data[1];
                Assert.Equal(1, obj.Id);
                if (applyNulls)
                {
                    Assert.Equal(2, obj.A); // cannot be null
                    Assert.Null(obj.B);
                    Assert.Null(obj.C);
                    Assert.Equal(AnEnum.B, obj.D);
                    Assert.Null(obj.E);
                }
                else
                {
                    Assert.Equal(2, obj.A);
                    Assert.Equal(2, obj.B);
                    Assert.Equal("def", obj.C);
                    Assert.Equal(AnEnum.B, obj.D);
                    Assert.Equal(AnEnum.B, obj.E);
                }
            }
            finally
            {
                SqlMapper.Settings.ApplyNullValues = oldSetting;
            }
        }

        private class NullTestClass
        {
            public int Id { get; set; }
            public int A { get; set; }
            public int? B { get; set; }
            public string C { get; set; }
            public AnEnum D { get; set; }
            public AnEnum? E { get; set; }

            public NullTestClass()
            {
                A = 2;
                B = 2;
                C = "def";
                D = AnEnum.B;
                E = AnEnum.B;
            }
        }
    }
}
