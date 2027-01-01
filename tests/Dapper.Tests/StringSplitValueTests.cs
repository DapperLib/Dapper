using System.Globalization;
using Xunit;

namespace Dapper.Tests
{
    [Collection(NonParallelDefinition.Name)]
    public class StringSplitValueTests : SqliteTypeTestBase
    {
        [FactSqlite]
        public void SplitValuesAreWrittenWithTheInvariantCulture()
        {
            int oldCount = SqlMapper.Settings.InListStringSplitCount;
            var oldCulture = CultureInfo.CurrentCulture;
            try
            {
                SqlMapper.Settings.InListStringSplitCount = 1;
                var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                culture.NumberFormat.NegativeSign = "~";
                CultureInfo.CurrentCulture = culture;

                Assert.Equal("-2147483648,0,2147483647", Split(new[] { int.MinValue, 0, int.MaxValue }));
                Assert.Equal("-9223372036854775808,9223372036854775807", Split(new[] { long.MinValue, long.MaxValue }));
                Assert.Equal("-32768,32767", Split(new[] { short.MinValue, short.MaxValue }));
                Assert.Equal("0,255", Split(new[] { byte.MinValue, byte.MaxValue }));
            }
            finally
            {
                CultureInfo.CurrentCulture = oldCulture;
                SqlMapper.Settings.InListStringSplitCount = oldCount;
            }
        }

        // only builds the command: string_split itself needs SQL Server
        private string Split(object values)
        {
            using var connection = GetSQLiteConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "select * from t where x in @ids";
#pragma warning disable CS0618 // internal usage only
            SqlMapper.PackListParameters(command, "ids", values);
#pragma warning restore CS0618
            return (string)command.Parameters[0].Value!;
        }
    }
}
