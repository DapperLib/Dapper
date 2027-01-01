using System;
using System.Data;
using System.Globalization;
using System.Threading.Tasks;
using Xunit;

#if NET6_0_OR_GREATER
namespace Dapper.Tests;

/* we do **NOT** expect this to work against System.Data
[Collection("DateTimeOnlyTests")]
public sealed class SystemSqlClientDateTimeOnlyTests : DateTimeOnlyTests<SystemSqlClientProvider> { }
*/
#if MSSQLCLIENT
[Collection("DateTimeOnlyTests")]
public sealed class MicrosoftSqlClientDateTimeOnlyTests : DateTimeOnlyTests<MicrosoftSqlClientProvider> { }
#endif
public abstract class DateTimeOnlyTests<TProvider> : TestBase<TProvider> where TProvider : DatabaseProvider
{
    public class HazDateTimeOnly
    {
        public string Name { get; set; } = "";
        public DateOnly Date { get; set; }
        public TimeOnly Time { get; set; }
        public DateOnly? NDate { get; set; }
        public TimeOnly? NTime { get; set; }
    }

    [Fact]
    public void TypedInOut()
    {
        var now = DateTime.Now;
        var args = new HazDateTimeOnly
        {
            Name = nameof(TypedInOut),
            Date = DateOnly.FromDateTime(now),
            Time = TimeOnly.FromDateTime(now),
            NDate = DateOnly.FromDateTime(now),
            NTime = TimeOnly.FromDateTime(now),
        };
        var row = connection.QuerySingle<HazDateTimeOnly>("select @name as [Name], @date as [Date], @time as [Time], @ndate as [NDate], @ntime as [NTime]", args);
        Assert.Equal(args.Name, row.Name);
        Assert.Equal(args.Date, row.Date);
        Assert.Equal(args.Time, row.Time);
        Assert.Equal(args.NDate, row.NDate);
        Assert.Equal(args.NTime, row.NTime);
    }

    [Fact]
    public async Task TypedInOutAsync()
    {
        var now = DateTime.Now;
        var args = new HazDateTimeOnly
        {
            Name = nameof(TypedInOutAsync),
            Date = DateOnly.FromDateTime(now),
            Time = TimeOnly.FromDateTime(now),
            NDate = DateOnly.FromDateTime(now),
            NTime = TimeOnly.FromDateTime(now),
        };
        var row = await connection.QuerySingleAsync<HazDateTimeOnly>("select @name as [Name], @date as [Date], @time as [Time], @ndate as [NDate], @ntime as [NTime]", args);
        Assert.Equal(args.Name, row.Name);
        Assert.Equal(args.Date, row.Date);
        Assert.Equal(args.Time, row.Time);
        Assert.Equal(args.NDate, row.NDate);
        Assert.Equal(args.NTime, row.NTime);
    }

    [Fact]
    public void UntypedInOut()
    {
        var now = DateTime.Now;
        var args = new DynamicParameters();
        var name = nameof(UntypedInOut);
        var date = DateOnly.FromDateTime(now);
        var time = TimeOnly.FromDateTime(now);
        args.Add("name", name);
        args.Add("date", date);
        args.Add("time", time);
        var row = connection.QuerySingle<dynamic>("select @name as [Name], @date as [Date], @time as [Time]", args);
        Assert.Equal(name, (string)row.Name);
        // untyped, observation is that these come back as DateTime and TimeSpan
        Assert.Equal(date, DateOnly.FromDateTime((DateTime)row.Date));
        Assert.Equal(time, TimeOnly.FromTimeSpan((TimeSpan)row.Time));
    }

    [Fact] // #2072: a datetime column into a DateOnly member - the provider boxes DateTime,
    // so this must convert rather than demand GetFieldValue<DateOnly> of a datetime column
    public void MembersFromDateTimeAndTimeSpanColumns()
    {
        var row = connection.QuerySingle<HazDateTimeOnly>(
            "select 'x' as [Name], cast('2019-10-01' as datetime) as [Date], cast('03:03:03' as time) as [Time], cast('2019-10-02' as datetime) as [NDate], cast('04:04:04' as time) as [NTime]");
        Assert.Equal(new DateOnly(2019, 10, 1), row.Date);
        Assert.Equal(new TimeOnly(3, 3, 3), row.Time);
        Assert.Equal(new DateOnly(2019, 10, 2), row.NDate);
        Assert.Equal(new TimeOnly(4, 4, 4), row.NTime);
    }

    [Fact] // #2227: the scalar form must not silently yield default(T)
    public void ScalarDateOnlyAndTimeOnly()
    {
        Assert.Equal(new DateOnly(2021, 1, 1), connection.QuerySingle<DateOnly>("select cast('2021-01-01' as date)"));
        Assert.Equal(new TimeOnly(3, 3, 3), connection.QuerySingle<TimeOnly>("select cast('03:03:03' as time)"));
        Assert.Equal(new DateOnly(2021, 1, 1), connection.QuerySingle<DateOnly?>("select cast('2021-01-01' as date)"));
    }

    [Fact] // #2270: a string column into a DateOnly member or scalar, without a type handler
    public void DateOnlyFromStringColumns()
    {
        var row = connection.QuerySingle<HazDateTimeOnly>(
            "select 'x' as [Name], cast('2024-10-31' as varchar(10)) as [Date], cast('2024-11-01' as nvarchar(10)) as [NDate]");
        Assert.Equal(new DateOnly(2024, 10, 31), row.Date);
        Assert.Equal(new DateOnly(2024, 11, 1), row.NDate);
        Assert.Equal(new DateOnly(2024, 10, 31), connection.QuerySingle<DateOnly>("select cast('2024-10-31' as varchar(10))"));
        Assert.Equal(new DateOnly(2024, 10, 31), connection.QuerySingle<DateOnly?>("select cast('2024-10-31' as varchar(10))"));
    }

    [Fact] // #2266: a registered handler must still be used for DateOnly/TimeOnly parameters
    public void RegisteredHandlerIsUsedForParameters()
    {
#pragma warning disable CS0618 // LookupDbType is marked for internal use
        try
        {
            SqlMapper.AddTypeHandler(DateOnlyAsStringHandler.Instance);
            SqlMapper.AddTypeHandler(TimeOnlyAsStringHandler.Instance);

            Assert.Equal(DbType.Object, SqlMapper.LookupDbType(typeof(DateOnly), "x", false, out var handler));
            Assert.Same(DateOnlyAsStringHandler.Instance, handler);
            Assert.Equal(DbType.Object, SqlMapper.LookupDbType(typeof(DateOnly?), "x", false, out handler));
            Assert.Same(DateOnlyAsStringHandler.Instance, handler);
            Assert.Equal(DbType.Object, SqlMapper.LookupDbType(typeof(TimeOnly), "x", false, out handler));
            Assert.Same(TimeOnlyAsStringHandler.Instance, handler);

            // the handlers send strings, so the server sees varchar rather than date/time
            var row = connection.QuerySingle<(string D, string ND, string T)>(
                "/* #2266 */ select cast(sql_variant_property(@d, 'BaseType') as varchar(20)), cast(sql_variant_property(@nd, 'BaseType') as varchar(20)), cast(sql_variant_property(@t, 'BaseType') as varchar(20))",
                new { d = new DateOnly(2024, 10, 31), nd = (DateOnly?)new DateOnly(2024, 11, 1), t = new TimeOnly(12, 30) });
            Assert.Equal(("varchar", "varchar", "varchar"), row);
        }
        finally
        {
            SqlMapper.AddTypeHandler(typeof(DateOnly), null);
            SqlMapper.AddTypeHandler(typeof(TimeOnly), null);
        }

        // without a handler, the built-in support applies again
        Assert.Null(SqlMapper.LookupDbType(typeof(DateOnly), "x", false, out var none));
        Assert.Null(none);
#pragma warning restore CS0618
    }

    private sealed class DateOnlyAsStringHandler : SqlMapper.TypeHandler<DateOnly>
    {
        public static readonly DateOnlyAsStringHandler Instance = new();
        public override void SetValue(IDbDataParameter parameter, DateOnly value)
        {
            parameter.DbType = DbType.AnsiString;
            parameter.Value = value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        public override DateOnly Parse(object value) => value switch
        {
            DateOnly d => d,
            DateTime dt => DateOnly.FromDateTime(dt),
            _ => DateOnly.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture),
        };
    }

    private sealed class TimeOnlyAsStringHandler : SqlMapper.TypeHandler<TimeOnly>
    {
        public static readonly TimeOnlyAsStringHandler Instance = new();
        public override void SetValue(IDbDataParameter parameter, TimeOnly value)
        {
            parameter.DbType = DbType.AnsiString;
            parameter.Value = value.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }
        public override TimeOnly Parse(object value) => value switch
        {
            TimeOnly t => t,
            TimeSpan ts => TimeOnly.FromTimeSpan(ts),
            _ => TimeOnly.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture),
        };
    }

    [Fact] // the pre-DateOnly reading of a date column must keep working
    public void DateColumnAsDateTime()
    {
        Assert.Equal(new DateTime(2021, 1, 1), connection.QuerySingle<DateTime>("select cast('2021-01-01' as date)"));
        Assert.Equal(new DateTime(2021, 1, 1), connection.QuerySingle<HazDateTime>("select cast('2021-01-01' as date) as [When]").When);
    }

    public class HazDateTime
    {
        public DateTime When { get; set; }
    }
}
#endif
