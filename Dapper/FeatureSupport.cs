using System;
using System.Data;

namespace Dapper
{
    /// <summary>
    /// Handles variances in features per DBMS
    /// </summary>
    internal sealed class FeatureSupport
    {
        private static readonly FeatureSupport
            Default = new FeatureSupport(false),
            Postgres = new FeatureSupport(true),
            ClickHouse = new FeatureSupport(true),
            YDB = new FeatureSupport(true, typedLists: true);

        /// <summary>
        /// Gets the feature set based on the passed connection
        /// </summary>
        /// <param name="connection">The connection to get supported features for.</param>
        public static FeatureSupport Get(IDbConnection? connection)
        {
            string? name = connection?.GetType().Name;
            if (string.Equals(name, "npgsqlconnection", StringComparison.OrdinalIgnoreCase)) return Postgres;
            if (string.Equals(name, "clickhouseconnection", StringComparison.OrdinalIgnoreCase)) return ClickHouse;
            if (string.Equals(name, "ydbconnection", StringComparison.OrdinalIgnoreCase)) return YDB;
            return Default;
        }

        private FeatureSupport(bool arrays, bool typedLists = false)
        {
            Arrays = arrays;
            TypedLists = typedLists;
        }

        /// <summary>
        /// True if the db supports array columns e.g. Postgresql
        /// </summary>
        public bool Arrays { get; }

        /// <summary>
        /// True if an array parameter must be a strongly typed array or list, not just any sequence e.g. YDB
        /// </summary>
        public bool TypedLists { get; }
    }
}
