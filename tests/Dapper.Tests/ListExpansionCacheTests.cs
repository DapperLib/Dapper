using Xunit;

namespace Dapper.Tests
{
    public class ListExpansionCacheTests : SqliteTypeTestBase
    {
        [FactSqlite]
        public void ManyDistinctListNamesAreEachExpanded()
        {
            using var connection = GetSQLiteConnection();
            // more names than Dapper keeps a cached Regex for, each one used twice
            for (int round = 0; round < 2; round++)
            {
                for (int i = 0; i < 1100; i++)
                {
                    var args = new DynamicParameters();
                    args.Add("ids" + i, new[] { i, i + 1 });
                    var count = connection.QuerySingle<long>($"select count(*) from (select {i} as x union all select {i + 2}) where x in @ids{i}", args);
                    Assert.Equal(1, count);
                }
            }
        }
    }
}
