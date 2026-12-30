# Avoiding SQL injection

Dapper runs the SQL text you give it. It does not build that text for you, and it (mostly) leaves it alone: the only rewrites are placeholders (for example list expansion) and numeric or `bool` literals, never your values as text. So avoiding SQL injection comes down to one rule: **never put untrusted values into the SQL string; pass them as parameters.**

## Which methods take raw SQL?

Every Dapper method that accepts a `sql` string (or a `CommandDefinition`, which holds one) runs that text. That includes the `IDbConnection` extension methods, in their sync and async forms, such as:

- `Query`, `QueryAsync`, `QueryUnbufferedAsync`
- `QueryFirst`, `QueryFirstOrDefault`, `QuerySingle`, `QuerySingleOrDefault` (and their async forms)
- `QueryMultiple`, `QueryMultipleAsync`
- `Execute`, `ExecuteAsync`
- `ExecuteScalar`, `ExecuteScalarAsync`
- `ExecuteReader`, `ExecuteReaderAsync`

So the question to ask of each call is not "is this method safe?" but "does the SQL text contain anything that came from outside?".

## Pass values as parameters

Unsafe, because the value becomes part of the SQL text:

```csharp
var name = GetNameFromRequest();

// concatenation
connection.Query<User>("select * from Users where Name = '" + name + "'");

// string interpolation is the same thing: it builds a string, not a parameter
connection.Query<User>($"select * from Users where Name = '{name}'");
```

With `name` set to `x' OR '1'='1`, both calls return every row.

Safe, because the value travels separately from the SQL text:

```csharp
connection.Query<User>("select * from Users where Name = @Name", new { Name = name });
```

The same call returns no rows for that input.

Parameters can come from an anonymous type, a POCO, or a `DynamicParameters` instance. Prefer an anonymous type almost every time: for ordinary SQL text, Dapper only sends the members that the SQL actually uses and omits the rest, so passing extra members does no harm. (Stored procedures are the exception: every member is sent as a parameter, so pass only the ones the procedure expects.) Reserve `DynamicParameters` for cases that need it, such as output parameters or values added conditionally while the SQL is assembled in pieces:

```csharp
var sql = "select * from Users where 1 = 1";
var parameters = new DynamicParameters();

if (role is not null)
{
    sql += " and Role = @Role"; // fixed text that you wrote
    parameters.Add("Role", role); // the value stays a parameter
}

var users = connection.Query<User>(sql, parameters);
```

## Lists of values

To use `IN`, pass the collection as a single parameter. Dapper expands it into one parameter per element:

```csharp
connection.Query<User>("select * from Users where Name in @Names", new { Names = names });
```

Do not build the list yourself with `string.Join`.

With Npgsql (PostgreSQL), Dapper does not expand the list: it passes it as a native array parameter, so `in @Names` fails. Use `where Name = any(@Names)` instead. It is still a single parameter, so it is just as safe.

With YDB, Dapper passes most lists as a single list parameter, too, but `in @Names` works as usual. Do not add parentheses: `in (@Names)` fails.

## Things that cannot be parameters

Parameters stand in for values. They cannot stand in for table names, column names, or keywords such as `asc` and `desc`. If one of those depends on user input, choose it from a list that you control instead of using the input directly:

```csharp
var allowed = new HashSet<string>(StringComparer.Ordinal) { "Name", "Role" };

if (!allowed.Contains(column))
    throw new ArgumentException("Unknown column.", nameof(column));

connection.Query<User>($"select {column} from Users where Id = @Id", new { Id = id });
```

## Dapper.SqlBuilder

`Dapper.SqlBuilder` methods such as `.Where(...)`, `.OrderBy(...)` and `.Select(...)` take SQL *fragments*. The same rule applies: the fragment is fixed text that you wrote, and values go in the builder's parameters, never interpolated into the fragment:

```csharp
builder.Where("Role = @Role", new { Role = role });
```

## Literal replacements

[Literal replacements](https://github.com/DapperLib/Dapper#literal-replacements) (`{=name}`) insert the value into the SQL text instead of sending a parameter. Dapper only allows them for `bool` and numeric types, and throws `NotSupportedException` for other types such as `string`:

```csharp
connection.Query("select * from Users where Id = {=Id}", new { Id = 2 }); // fine
connection.Query("select * from Users where Name = {=Name}", new { Name = name }); // throws
```

Because the value is written into the text, use them for fixed values such as a status code, not for values that come from users.

## Stored procedures

A SQL string that is a single bare name, such as `connection.Execute("MyProc", ...)`, is run as a stored procedure (Dapper infers `CommandType.StoredProcedure` when the text has no whitespace, operators, comments or semicolons); you can also say so explicitly with `commandType: CommandType.StoredProcedure`. Passing parameters to a stored procedure keeps the values out of the SQL text. A stored procedure that builds dynamic SQL internally can still be vulnerable, so the rule applies there too.

## Checklist

- Every value that comes from outside is a parameter.
- No string concatenation or interpolation builds the SQL text from outside values.
- Table names, column names and sort directions come from a fixed list.
- Literal replacements are used only for fixed `bool` or numeric values.
