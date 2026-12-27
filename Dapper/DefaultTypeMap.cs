using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;

namespace Dapper
{
    /// <summary>
    /// Represents default type mapping strategy used by Dapper
    /// </summary>
    public sealed class DefaultTypeMap : SqlMapper.ITypeMap
    {
        private readonly FieldInfo[] _fields;
        private readonly Type _type;

        /// <summary>
        /// Creates default type map
        /// </summary>
        /// <param name="type">Entity type</param>
        public DefaultTypeMap(Type type)
        {
            if (type is null)
                throw new ArgumentNullException(nameof(type));

            _fields = GetSettableFields(type);
            Properties = GetSettableProps(type);
            _type = type;
        }

        internal static MethodInfo GetPropertySetterOrThrow(PropertyInfo propertyInfo, Type type)
        {
            return GetPropertySetter(propertyInfo, type) ?? Throw(propertyInfo);

            static MethodInfo Throw(PropertyInfo propertyInfo) => throw new InvalidOperationException("Property setting not found for: " + propertyInfo?.Name);
        }
        [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "The property was obtained from the mapped type and its setter must be preserved whenever the property is preserved.")]
        internal static MethodInfo? GetPropertySetter(PropertyInfo propertyInfo, Type type)
        {
            if (propertyInfo.DeclaringType == type) return propertyInfo.GetSetMethod(true);

            return propertyInfo.DeclaringType!.GetProperty(
                   propertyInfo.Name,
                   BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                   Type.DefaultBinder,
                   propertyInfo.PropertyType,
                   Array.ConvertAll(propertyInfo.GetIndexParameters(), p => p.ParameterType),
                   null)!.GetSetMethod(true);
        }

        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Dapper's runtime mapping contract requires the mapped type's properties to be preserved.")]
        internal static List<PropertyInfo> GetSettableProps(Type t)
        {
            return t
                  .GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                  .Where(p => GetPropertySetter(p, t) is not null)
                  .ToList();
        }

        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Dapper's runtime mapping contract requires the mapped type's fields to be preserved.")]
        private static FieldInfo[] GetSettableFields(Type t)
        {
            return t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        }

        /// <summary>
        /// Finds best constructor
        /// </summary>
        /// <param name="names">DataReader column names</param>
        /// <param name="types">DataReader column types</param>
        /// <returns>Matching constructor or default one</returns>
        public ConstructorInfo? FindConstructor(string[] names, Type[] types)
        {
            ConstructorInfo? fallback = null;
            int fallbackCount = 0;
            var constructors = _type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (ConstructorInfo ctor in constructors.OrderBy(c => c.IsPublic ? 0 : (c.IsPrivate ? 2 : 1)).ThenBy(c => c.GetParameters().Length))
            {
                ParameterInfo[] ctorParameters = ctor.GetParameters();
                if (ctorParameters.Length == 0)
                    return ctor;

                if (ctorParameters.Length != types.Length)
                    continue;

                bool needsConversion = false;
                int i = 0;
                for (; i < ctorParameters.Length; i++)
                {
                    if (EqualsCI(ctorParameters[i].Name, names[i]))
                    { } // exact match
                    else if (MatchNamesWithUnderscores && EqualsCIU(ctorParameters[i].Name, names[i]))
                    { } // match after applying underscores
                    else
                    {
                        // not a name match
                        break;
                    }

                    var columnType = Nullable.GetUnderlyingType(types[i]) ?? types[i];
                    if (columnType == typeof(byte[]) && ctorParameters[i].ParameterType.FullName == SqlMapper.LinqBinary)
                        continue;
                    var unboxedType = Nullable.GetUnderlyingType(ctorParameters[i].ParameterType) ?? ctorParameters[i].ParameterType;
                    if ((unboxedType != columnType && !SqlMapper.HasTypeHandler(unboxedType))
                        && !(unboxedType.IsEnum && Enum.GetUnderlyingType(unboxedType) == columnType)
                        && !(unboxedType == typeof(char) && columnType == typeof(string))
                        && !(unboxedType.IsEnum && columnType == typeof(string)))
                    {
                        // Use the same conversion as property mapping, but prefer an existing match.
                        if (unboxedType == typeof(bool)
                            && Type.GetTypeCode(types[i]) is >= TypeCode.SByte and <= TypeCode.Decimal
                            && !types[i].IsEnum)
                        {
                            needsConversion = true;
                            continue;
                        }
                        break;
                    }
                }

                if (i == ctorParameters.Length)
                {
                    if (!needsConversion) return ctor;
                    fallback = ctor;
                    fallbackCount++;
                }
            }

            // Avoid choosing between overloads that only match via numeric-to-boolean conversion.
            return fallbackCount == 1 ? fallback : null;
        }

        /// <summary>
        /// Returns the constructor, if any, that has the ExplicitConstructorAttribute on it.
        /// </summary>
        public ConstructorInfo? FindExplicitConstructor()
        {
            var constructors = _type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var withAttr = constructors.Where(c => c.GetCustomAttributes(typeof(ExplicitConstructorAttribute), true).Length > 0).ToList();

            if (withAttr.Count == 1)
            {
                return withAttr[0];
            }

            return null;
        }

        /// <summary>
        /// Gets mapping for constructor parameter
        /// </summary>
        /// <param name="constructor">Constructor to resolve</param>
        /// <param name="columnName">DataReader column name</param>
        /// <returns>Mapping implementation</returns>
        public SqlMapper.IMemberMap GetConstructorParameter(ConstructorInfo constructor, string columnName)
        {
            var param = MatchFirstOrDefault(constructor.GetParameters(), columnName, static p => p.Name) ?? Throw(columnName);
            return new SimpleMemberMap(columnName, param);

            static ParameterInfo Throw(string name) => throw new ArgumentException("Constructor parameter not found for " + name);
        }

        /// <summary>
        /// Gets member mapping for column
        /// </summary>
        /// <param name="columnName">DataReader column name</param>
        /// <returns>Mapping implementation</returns>
        public SqlMapper.IMemberMap? GetMember(string columnName)
        {
            var property = MatchFirstOrDefault(Properties, columnName, static p => p.Name);

            if (property is not null)
                return new SimpleMemberMap(columnName, property);

            // roslyn automatically implemented properties, in particular for get-only properties: <{Name}>k__BackingField;
            var backingFieldName = "<" + columnName + ">k__BackingField";

            // preference order is:
            // exact match over underscore match, exact case over wrong case, backing fields over regular fields, match-inc-underscores over match-exc-underscores
            var field = Array.Find(_fields, p => string.Equals(p.Name, columnName, StringComparison.Ordinal))
                ?? Array.Find(_fields, p => string.Equals(p.Name, backingFieldName, StringComparison.Ordinal))
                ?? Array.Find(_fields, p => string.Equals(p.Name, columnName, StringComparison.OrdinalIgnoreCase))
                ?? Array.Find(_fields, p => string.Equals(p.Name, backingFieldName, StringComparison.OrdinalIgnoreCase));

            if (field is null && MatchNamesWithUnderscores)
            {
                var effectiveColumnName = columnName.Replace("_", "");
                backingFieldName = "<" + effectiveColumnName + ">k__BackingField";

                field = Array.Find(_fields, p => string.Equals(p.Name, effectiveColumnName, StringComparison.Ordinal))
                    ?? Array.Find(_fields, p => string.Equals(p.Name, backingFieldName, StringComparison.Ordinal))
                    ?? Array.Find(_fields, p => string.Equals(p.Name, effectiveColumnName, StringComparison.OrdinalIgnoreCase))
                    ?? Array.Find(_fields, p => string.Equals(p.Name, backingFieldName, StringComparison.OrdinalIgnoreCase));
            }

            if (field is not null)
                return new SimpleMemberMap(columnName, field);

            return null;
        }
        /// <summary>
        /// Should column names like User_Id be allowed to match properties/fields like UserId ?
        /// </summary>
        public static bool MatchNamesWithUnderscores { get; set; }

        static T? MatchFirstOrDefault<T>(IList<T>? members, string? name, Func<T, string?> selector) where T : class
        {
            if (members is { Count: > 0 })
            {
                // try exact first
                foreach (var member in members)
                {
                    if (string.Equals(name, selector(member), StringComparison.Ordinal))
                    {
                        return member;
                    }
                }
                // then exact ignoring case
                foreach (var member in members)
                {
                    if (string.Equals(name, selector(member), StringComparison.OrdinalIgnoreCase))
                    {
                        return member;
                    }
                }
                if (MatchNamesWithUnderscores)
                {
                    // same again, minus underscore delta
                    name = name?.Replace("_", "");

                    // match normalized column name vs actual property name
                    foreach (var member in members)
                    {
                        if (string.Equals(name, selector(member), StringComparison.Ordinal))
                        {
                            return member;
                        }
                    }
                    foreach (var member in members)
                    {
                        if (string.Equals(name, selector(member), StringComparison.OrdinalIgnoreCase))
                        {
                            return member;
                        }
                    }

                    // match normalized column name vs normalized property name
                    foreach (var member in members)
                    {
                        if (string.Equals(name, selector(member)?.Replace("_", ""), StringComparison.Ordinal))
                        {
                            return member;
                        }
                    }
                    foreach (var member in members)
                    {
                        if (string.Equals(name, selector(member)?.Replace("_", ""), StringComparison.OrdinalIgnoreCase))
                        {
                            return member;
                        }
                    }
                }
            }
            return null;
        }

        internal static bool EqualsCI(string? x, string? y)
            => string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        internal static bool EqualsCIU(string? x, string? y)
            => string.Equals(x?.Replace("_", ""), y?.Replace("_", ""), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The settable properties for this typemap
        /// </summary>
        public List<PropertyInfo> Properties { get; }
    }
}
