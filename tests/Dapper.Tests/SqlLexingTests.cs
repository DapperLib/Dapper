using System.Collections.Generic;
using Dapper.SqlAnalysis.Lexing;
using Xunit;

namespace Dapper.Tests
{
    /// <summary>
    /// The shared lexer (Dapper.SqlLexing.Sources) compiles into Dapper as internal source; this
    /// checks it is present and behaves as it does in Dapper.AOT.
    /// </summary>
    public class SqlLexingTests
    {
        [Theory]
        [InlineData("select * from t where id = @id", "id")]
        [InlineData("select @a, :b -- @c\nfrom t where x = '@d' and y = /* @e */ @f", "a,b,f")]
        [InlineData("select @@rowcount, x::int from t where id = @id", "id")]
        public void FindsOnlyRealPlaceholders(string sql, string expected)
        {
            var names = new List<string>();
            var scanner = new SqlScanner(sql, SqlDialect.General);
            while (scanner.TryNext(out var token))
            {
                if (token.Kind == SqlTokenKind.NamedParameter) names.Add(token.GetParameterName(sql));
            }
            Assert.Equal(expected, string.Join(",", names));
        }

        [Fact]
        public void DollarQuotesOnPostgreSql()
        {
            const string sql = "select $$ @x $$, $tag$ @y $tag$, @z";
            var names = new List<string>();
            foreach (var token in SqlTokenizer.Tokenize(sql, SqlDialect.PostgreSql))
            {
                if (token.Kind == SqlTokenKind.NamedParameter) names.Add(token.GetParameterName(sql));
            }
            Assert.Equal("z", string.Join(",", names));
        }
    }
}
