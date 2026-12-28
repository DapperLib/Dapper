using System;
using System.Collections.Generic;

namespace Dapper
{
    public static partial class SqlMapper
    {
        private sealed class DapperTable
        {
            private string[] fieldNames;
            private Type[] fieldTypes;
            private readonly Dictionary<string, int> fieldNameLookup;

            internal string[] FieldNames => fieldNames;
            internal Type[] FieldTypes => fieldTypes;

            public DapperTable(string[] fieldNames, Type[] fieldTypes)
            {
                this.fieldNames = fieldNames ?? throw new ArgumentNullException(nameof(fieldNames));
                this.fieldTypes = fieldTypes ?? throw new ArgumentNullException(nameof(fieldTypes));

                fieldNameLookup = new Dictionary<string, int>(fieldNames.Length, StringComparer.Ordinal);
                // if there are dups, we want the **first** key to be the "winner" - so iterate backwards
                for (int i = fieldNames.Length - 1; i >= 0; i--)
                {
                    string key = fieldNames[i];
                    if (key is not null) fieldNameLookup[key] = i;
                }
            }

            internal int IndexOfName(string name)
            {
                return (name is not null && fieldNameLookup.TryGetValue(name, out int result)) ? result : -1;
            }

            internal int AddField(string name)
            {
                if (name is null) throw new ArgumentNullException(nameof(name));
                if (fieldNameLookup.ContainsKey(name)) throw new InvalidOperationException("Field already exists: " + name);
                int oldLen = fieldNames.Length;
                Array.Resize(ref fieldNames, oldLen + 1); // yes, this is sub-optimal, but this is not the expected common case
                Array.Resize(ref fieldTypes, oldLen + 1);
                fieldTypes[oldLen] = typeof(object); // added after the query, so no column type to report
                fieldNames[oldLen] = name;
                fieldNameLookup[name] = oldLen;
                return oldLen;
            }

            internal bool FieldExists(string key) => key is not null && fieldNameLookup.ContainsKey(key);

            public int FieldCount => fieldNames.Length;
        }
    }
}
