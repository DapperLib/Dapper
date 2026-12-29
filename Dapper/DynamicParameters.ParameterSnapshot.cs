using System.Data;

namespace Dapper
{
    public partial class DynamicParameters
    {
        /// <summary>
        /// The stored value and settings of one parameter at the time of capture.
        /// </summary>
        public sealed class ParameterSnapshot
        {
            internal ParameterSnapshot(string name, object? value, ParameterDirection direction,
                DbType? dbType, int? size, byte? precision, byte? scale)
            {
                Name = name;
                Value = value;
                Direction = direction;
                DbType = dbType;
                Size = size;
                Precision = precision;
                Scale = scale;
            }

            /// <summary>The name as listed in <see cref="DynamicParameters.ParameterNames"/>.</summary>
            public string Name { get; }

            /// <summary>The stored value. Mutable objects are shared with the parameter bag.</summary>
            public object? Value { get; }

            /// <summary>The parameter direction.</summary>
            public ParameterDirection Direction { get; }

            /// <summary>The stored database type, or null if unspecified.</summary>
            public DbType? DbType { get; }

            /// <summary>The stored size, or null if unspecified.</summary>
            public int? Size { get; }

            /// <summary>The stored precision, or null if unspecified.</summary>
            public byte? Precision { get; }

            /// <summary>The stored scale, or null if unspecified.</summary>
            public byte? Scale { get; }
        }
    }
}
