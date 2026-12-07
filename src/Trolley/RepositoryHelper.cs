using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Trolley;

public static class RepositoryHelper
{
    private static readonly ConcurrentDictionary<Type, List<MemberInfo>> typeMemberInfos = new();
    private static readonly ConcurrentDictionary<int, Func<object, object[], object>> memberGetterCache = new();
    private static readonly ConcurrentDictionary<int, Action<object, object>> memberSetterCache = new();

    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Delegate>> readerValueDeserializerCache = new();

    private static readonly ConcurrentDictionary<int, Func<object, IDictionary<string, object>, object[], string>> shardingTableGetters = new();
    private static readonly ConcurrentDictionary<int, (bool, Action<object, IDictionary<string, object>>)> shardingValuesSetters = new();

    private static readonly ConcurrentDictionary<int, Action<IDataParameterCollection, IOrmProvider, object>> queryRawSqlCommandInitializerCache = new();

    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> queryByCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> queryBysCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> queryByIdCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> queryByIdsCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> existsByCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> existsBysCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> existsByIdCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> existsByIdsCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> deleteByCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> deleteBysCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> deleteByIdCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> deleteByIdsCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> whereByCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> whereBysCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> whereByIdCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> whereByIdsCommandInitializerCache = new();

    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, object>> createWithCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, object>> updateWithCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, object>> createOrUpdateWithCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, object>> createWithBulkCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, object>> updateWithBulkCommandInitializerCache = new();
    private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<int, object>> createOrUpdateWithBulkCommandInitializerCache = new();

    private static readonly ConcurrentDictionary<int, Delegate> readerDeserializerGetters = new();
    private static readonly ConcurrentDictionary<int, Delegate> readerDeserializerAsyncGetters = new();

    private static readonly ConcurrentDictionary<Type, Func<object>> creatorCache = new();
    private static readonly ConcurrentDictionary<int, Func<object[], object>> parameterizedCreatorCache = new();

    /// <summary>
    /// 字典参数使用
    /// </summary>
    /// <param name="dbContext"></param>
    /// <param name="dbContextExpr"></param>
    /// <param name="dbParametersExpr"></param>
    /// <param name="ormProviderExpr"></param>
    /// <param name="parameterNameExpr"></param>
    /// <param name="fieldValueExpr"></param>
    /// <param name="memberMapperExpr"></param>
    /// <param name="blockBodies"></param>
    private static void AddValueParameter(DbContext dbContext, Expression dbContextExpr, Expression dbParametersExpr, Expression ormProviderExpr,
        Expression parameterNameExpr, Expression fieldValueExpr, Expression memberMapperExpr, List<Expression> blockBodies)
    {
        var typeHandlerExpr = Expression.Property(memberMapperExpr, nameof(MemberMap.TypeHandler));
        var methodInfo = typeof(ITypeHandler).GetMethod(nameof(ITypeHandler.ToFieldValue));
        Expression parameterValueExpr = fieldValueExpr;
        if (fieldValueExpr.Type != typeof(object))
            parameterValueExpr = Expression.Convert(fieldValueExpr, typeof(object));
        var typeHandlerValueExpr = Expression.Call(typeHandlerExpr, methodInfo, parameterValueExpr);

        var targetTypeExpr = Expression.Property(memberMapperExpr, nameof(MemberMap.MappedTargetType));
        methodInfo = typeof(IOrmProvider).GetMethod(nameof(IOrmProvider.GetParameterValueGetter));

        var fieldValueTypeExpr = Expression.Call(fieldValueExpr, typeof(object).GetMethod(nameof(object.GetType)));
        var isNullableExpr = Expression.IsFalse(Expression.Property(memberMapperExpr, nameof(MemberMap.IsRequired)));
        var valueGetterExpr = Expression.Call(ormProviderExpr, methodInfo, fieldValueTypeExpr, targetTypeExpr, isNullableExpr, dbContextExpr);
        var valueGetterValueExpr = Expression.Invoke(valueGetterExpr, parameterValueExpr);

        //var fieldValue = itemValue == null ? DBNull.Value : memberMapper.TypeHandler == null? valueGetterValue : typeHandlerValue;
        //dbParameters.Add(ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue);
        var typeHandlerConditionExpr = Expression.Equal(typeHandlerExpr, Expression.Constant(null));
        var typedValueExpr = Expression.Condition(typeHandlerConditionExpr, valueGetterValueExpr, typeHandlerValueExpr);
        var conditionExpr = Expression.Equal(fieldValueExpr, Expression.Constant(null));
        var dbFieldValueExpr = Expression.Condition(conditionExpr, Expression.Constant(DBNull.Value), typedValueExpr);

        methodInfo = typeof(IOrmProvider).GetMethod(nameof(IOrmProvider.CreateParameter), [typeof(string), typeof(object), typeof(object)]);
        var nativeDbTypeExpr = Expression.Property(memberMapperExpr, nameof(MemberMap.NativeDbType));
        var dbParameterExpr = Expression.Call(ormProviderExpr, methodInfo, parameterNameExpr, nativeDbTypeExpr, dbFieldValueExpr);

        methodInfo = typeof(IList).GetMethod(nameof(IDataParameterCollection.Add), [typeof(object)]);
        var typeHandlerAddParametersExpr = Expression.Call(dbParametersExpr, methodInfo, dbParameterExpr);
        blockBodies.Add(Expression.Call(dbParametersExpr, methodInfo, dbParameterExpr));
    }
    public static void AddValueParameter(Expression dbParametersExpr, Expression ormProviderExpr, Expression parameterNameExpr, Expression parameterValueExpr, List<Expression> blockBodies)
    {
        var fieldValueExpr = parameterValueExpr;
        var fieldValueType = parameterValueExpr.Type;
        var addMethodInfo = typeof(IList).GetMethod(nameof(IDataParameterCollection.Add));
        bool isNullableType = fieldValueType.IsNullableType(out var underlyingType);
        if (underlyingType.IsEnumType(out var enumUnderlyingType))
            fieldValueExpr = Expression.Convert(fieldValueExpr, enumUnderlyingType);
        if (fieldValueExpr.Type != typeof(object))
            fieldValueExpr = Expression.Convert(fieldValueExpr, typeof(object));

        var methodInfo = typeof(IOrmProvider).GetMethod(nameof(IOrmProvider.CreateParameter), [typeof(string), typeof(object)]);
        var typedParameterExpr = Expression.Call(ormProviderExpr, methodInfo, parameterNameExpr, fieldValueExpr);
        Expression addParameterExpr = Expression.Call(dbParametersExpr, addMethodInfo, typedParameterExpr);

        if (isNullableType)
        {
            var equalsExpr = Expression.Equal(parameterValueExpr, Expression.Constant(null));
            var nullExpr = Expression.Call(ormProviderExpr, methodInfo, parameterNameExpr, Expression.Constant(DBNull.Value));
            var addNullExpr = Expression.Call(dbParametersExpr, addMethodInfo, nullExpr);
            addParameterExpr = Expression.IfThenElse(equalsExpr, addNullExpr, addParameterExpr);
        }
        blockBodies.Add(addParameterExpr);
    }
    private static void AddMemberValueParameter(DbContext dbContext, Expression dbParametersExpr, Expression ormProviderExpr, Type parameterType,
        Expression parameterNameExpr, Expression parameterValueExpr, MemberMap memberMapper, List<ParameterExpression> blockParameters, List<Expression> blockBodies)
    {
        var fieldValueExpr = Expression.Variable(typeof(object), $"{memberMapper.MemberName.ToCamel()}Value");
        blockParameters.Add(fieldValueExpr);

        MethodInfo methodInfo = null;
        Expression memberValueExpr = parameterValueExpr;
        if (memberMapper.TypeHandler != null)
        {
            methodInfo = typeof(ITypeHandler).GetMethod(nameof(ITypeHandler.ToFieldValue));
            var typeHandlerExpr = Expression.Constant(memberMapper.TypeHandler);
            if (memberValueExpr.Type != typeof(object))
                memberValueExpr = Expression.Convert(memberValueExpr, typeof(object));
            memberValueExpr = Expression.Call(typeHandlerExpr, methodInfo, memberValueExpr);
        }
        else if (parameterType.ToUnderlyingType() != memberMapper.MappedTargetType)
        {
            var ormProvider = dbContext.OrmProvider;
            var valueGetter = ormProvider.GetParameterValueGetter(parameterType, memberMapper.MappedTargetType, !memberMapper.IsRequired, dbContext.Options);
            if (memberValueExpr.Type != typeof(object))
                memberValueExpr = Expression.Convert(memberValueExpr, typeof(object));
            memberValueExpr = Expression.Invoke(Expression.Constant(valueGetter), memberValueExpr);
        }
        if (memberValueExpr.Type != typeof(object))
            memberValueExpr = Expression.Convert(memberValueExpr, typeof(object));
        if (!memberMapper.IsRequired && parameterType.IsNullableType(out _))
        {
            var conditionExpr = Expression.Equal(parameterValueExpr, Expression.Constant(null));
            var dbNullExpr = Expression.Constant(memberMapper.DefaultValue, typeof(object));
            memberValueExpr = Expression.Condition(conditionExpr, dbNullExpr, memberValueExpr);
        }
        blockBodies.Add(Expression.Assign(fieldValueExpr, memberValueExpr));

        Expression nativeDbTypeExpr = Expression.Constant(memberMapper.NativeDbType, typeof(object));
        methodInfo = typeof(IOrmProvider).GetMethod(nameof(IOrmProvider.CreateParameter), [typeof(string), typeof(object), typeof(object)]);
        var dbParameterExpr = Expression.Call(ormProviderExpr, methodInfo, parameterNameExpr, nativeDbTypeExpr, fieldValueExpr);
        methodInfo = typeof(IList).GetMethod(nameof(IDataParameterCollection.Add));
        blockBodies.Add(Expression.Call(dbParametersExpr, methodInfo, dbParameterExpr));
    }
    public static string BuildSelectFieldsSqlPart(DbContext dbContext, EntityMap entityMapper, Type parametersType)
    {
        var builder = new StringBuilder();
        var memberInfos = GetMembers(parametersType).Where(f => f.CanWrite).ToList();

        var index = 0;
        var ormProvider = dbContext.OrmProvider;
        var isCanMapToHandler = dbContext.EntityMapProvider.IsCanMapTo;
        foreach (var memberInfo in memberInfos)
        {
            if (!entityMapper.TryGetMemberMap(memberInfo.Name, out var memberMapper)
                || memberMapper.IsIgnore || memberMapper.IsNavigation)
                continue;

            if (index > 0) builder.Append(',');
            builder.Append(ormProvider.GetFieldName(memberMapper.FieldName));
            if (!isCanMapToHandler(memberMapper.FieldName, memberInfo.Name))
                builder.Append(" AS " + ormProvider.GetFieldName(memberMapper.MemberName));
            index++;
        }
        return builder.ToString();
    }
    public static Action<IDataParameterCollection, IOrmProvider, object> BuildRawSqlCommandInitializer(IOrmProvider ormProvider, string rawSql, object parameters)
    {
        Action<IDataParameterCollection, IOrmProvider, object> commandInitializer = null;
        if (parameters is IDictionary<string, object>)
        {
            commandInitializer = (dbParameters, ormProvider, parameter) =>
            {
                var dict = parameter as IDictionary<string, object>;
                foreach (var item in dict)
                {
                    var parameterName = ormProvider.ParameterPrefix + item.Key;
                    if (!Regex.IsMatch(rawSql, parameterName + @"([^\p{L}\p{N}_]+|$)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant))
                        continue;
                    var dbParameter = ormProvider.CreateParameter(parameterName, dict[item.Key]);
                    dbParameters.Add(dbParameter);
                }
            };
        }
        else
        {
            var parameterType = parameters.GetType();
            var cacheKey = HashCode.Combine(rawSql, parameterType);
            commandInitializer = queryRawSqlCommandInitializerCache.GetOrAdd(cacheKey, f =>
            {
                var memberInfos = parameterType.GetMembers(BindingFlags.Public | BindingFlags.Instance)
                    .Where(f => f.MemberType == MemberTypes.Property || f.MemberType == MemberTypes.Field).ToList();
                var dbParametersExpr = Expression.Parameter(typeof(IDataParameterCollection), "dbParameters");
                var ormProviderExpr = Expression.Parameter(typeof(IOrmProvider), "ormProvider");
                var parameterExpr = Expression.Parameter(typeof(object), "parameter");

                var typedParameterExpr = Expression.Variable(parameterType, "typedParameter");
                var blockParameters = new List<ParameterExpression>();
                var blockBodies = new List<Expression>();
                blockParameters.Add(typedParameterExpr);
                blockBodies.Add(Expression.Assign(typedParameterExpr, Expression.Convert(parameterExpr, parameterType)));
                foreach (var memberInfo in memberInfos)
                {
                    var parameterName = ormProvider.ParameterPrefix + memberInfo.Name;
                    if (!Regex.IsMatch(rawSql, parameterName + @"([^\p{L}\p{N}_]+|$)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant))
                        continue;
                    var parameterNameExpr = Expression.Constant(parameterName);
                    var fieldValueExpr = Expression.PropertyOrField(typedParameterExpr, memberInfo.Name);
                    AddValueParameter(dbParametersExpr, ormProviderExpr, parameterNameExpr, fieldValueExpr, blockBodies);
                }
                return Expression.Lambda<Action<IDataParameterCollection, IOrmProvider, object>>(
                    Expression.Block(blockParameters, blockBodies), dbParametersExpr, ormProviderExpr, parameterExpr).Compile();
            });
        }
        return commandInitializer;
    }

    public static Func<IDataParameterCollection, DbContext, object, string> BuildWhereCommandInitializer(DbContext dbContext, Type entityType, object whereObjs, int commandType, bool isUseKey, bool isMultiple, bool isBulk)
    {
        //commandType: 1 query, 2 exists, 3 delete, 4 update
        Type whereObjType = null;
        bool isDictionary = false;
        if (isBulk)
        {
            object firstWhereObj = null;
            var typedWhereObjs = whereObjs as IEnumerable;
            foreach (var whereObj in typedWhereObjs)
            {
                firstWhereObj = whereObj;
                break;
            }
            if (firstWhereObj is IDictionary<string, object> dict)
            {
                isDictionary = true;
                whereObjType = typeof(IDictionary<string, object>);
            }
            else whereObjType = firstWhereObj.GetType();
        }
        else whereObjType = whereObjs.GetType();
        if (!isUseKey && !isDictionary && !whereObjType.IsEntityType(out _))
            throw new NotSupportedException("不支持的whereObjs参数类型，只支持实体类型或是多字段的Struct类型");
        bool hasWhere = whereObjs != null;

        ConcurrentDictionary<Type, ConcurrentDictionary<int, Func<IDataParameterCollection, DbContext, object, string>>> commandInitializerCache = null;
        switch (commandType)
        {
            case 1:
                if (isBulk) commandInitializerCache = isUseKey ? queryByIdsCommandInitializerCache : queryBysCommandInitializerCache;
                else commandInitializerCache = isUseKey ? queryByIdCommandInitializerCache : queryByCommandInitializerCache;
                break;
            case 2:
                if (isBulk) commandInitializerCache = isUseKey ? existsByIdsCommandInitializerCache : existsBysCommandInitializerCache;
                else commandInitializerCache = isUseKey ? existsByIdCommandInitializerCache : existsByCommandInitializerCache;
                break;
            case 3:
                if (isBulk) commandInitializerCache = isUseKey ? deleteByIdsCommandInitializerCache : deleteBysCommandInitializerCache;
                else commandInitializerCache = isUseKey ? deleteByIdCommandInitializerCache : deleteByCommandInitializerCache;
                break;
            case 4:
                if (isBulk) commandInitializerCache = isUseKey ? whereByIdsCommandInitializerCache : whereBysCommandInitializerCache;
                else commandInitializerCache = isUseKey ? whereByIdCommandInitializerCache : whereByCommandInitializerCache;
                break;
            default: throw new NotSupportedException($"不支持的命令类型:{commandType}");
        }
        var typedCommandInitializerCache = commandInitializerCache.GetOrAdd(entityType, f => new());
        var cacheKey = HashCode.Combine(dbContext.OrmProvider.OrmProviderType, dbContext.EntityMapProvider, entityType, whereObjType, isMultiple);
        return typedCommandInitializerCache.GetOrAdd(cacheKey, f =>
        {
            string headSql = null, tailSql = null;
            var entityMapper = dbContext.EntityMapProvider.GetEntityMap(entityType);
            switch (commandType)
            {
                case 1:
                    var fieldSql = BuildSelectFieldsSqlPart(dbContext, entityMapper, entityType);
                    headSql = $"SELECT {fieldSql}";
                    break;
                case 2:
                    headSql = "SELECT 1";
                    tailSql = " LIMIT 1";
                    break;
                case 3:
                    headSql = "DELETE";
                    break;
            }
            if (!hasWhere && commandType < 4)
            {
                var ormProvider = dbContext.OrmProvider;
                headSql += $" FROM {ormProvider.GetTableName(entityMapper.TableName)}";
                if (commandType == 2) headSql += tailSql;
                return (dbParameters, dbContext, parameters) => headSql;
            }
            var commandInitializer = BuildWhereObjsCommandInitializer(dbContext, entityType, whereObjType, isUseKey, false, isMultiple, isBulk, headSql, tailSql);
            if (isDictionary && isBulk)
            {
                var typedCommandInitializer = commandInitializer as Func<IDataParameterCollection, List<Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string>>, DbContext, object, string>;
                return (dbParameters, dbContext, whereObjs) =>
                 {
                     IDictionary<string, object> dict = null;
                     var typedWhereObjs = whereObjs as IEnumerable;
                     foreach (var whereObj in typedWhereObjs)
                     {
                         dict = whereObj as IDictionary<string, object>;
                         break;
                     }
                     var valueSetters = BuildBulkDictKeysValueSetters(dbContext, entityType, dict);
                     return typedCommandInitializer.Invoke(dbParameters, valueSetters, dbContext, whereObjs);
                 };
            }
            return commandInitializer as Func<IDataParameterCollection, DbContext, object, string>;
        });
    }
    private static object BuildWhereObjsCommandInitializer(DbContext dbContext, Type entityType,
        Type whereObjType, bool isUseKey, bool isWithKey, bool isMultiple, bool isBulk, string headSql, string tailSql)
    {
        object commandInitializer = null;
        var dbParametersExpr = Expression.Parameter(typeof(IDataParameterCollection), "dbParameters");
        var dbContextExpr = Expression.Parameter(typeof(DbContext), "dbContext");
        var whereObjExpr = Expression.Parameter(typeof(object), "whereObj");
        var builderExpr = Expression.Variable(typeof(StringBuilder), "builder");

        ParameterExpression valueSettersExpr = null;
        var blockParameters = new List<ParameterExpression>() { builderExpr };
        var blockBodies = new List<Expression>();

        var constructor = typeof(StringBuilder).GetConstructor(Type.EmptyTypes);
        var newExpr = Expression.New(constructor);
        blockBodies.Add(Expression.Assign(builderExpr, newExpr));

        var ormProvider = dbContext.OrmProvider;
        var entityMapper = dbContext.EntityMapProvider.GetEntityMap(entityType);
        var isMultiKeys = entityMapper.KeyMembers.Count > 1;
        bool isInExpr = isBulk && isUseKey && !isMultiKeys;

        MethodInfo methodInfo = null;
        var appendMethodInfo = typeof(StringBuilder).GetMethod(nameof(StringBuilder.Append), [typeof(string)]);
        var concatMethodInfo = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)]);
        var countProperty = typeof(ICollection).GetProperty(nameof(ICollection.Count));
        var dictItemPropertyInfo = typeof(IDictionary<string, object>).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.GetIndexParameters().Length == 1 && p.GetIndexParameters()[0].ParameterType == typeof(string)).First();

        bool isDictionary = typeof(IDictionary<string, object>).IsAssignableFrom(whereObjType);
        Type valueSettersType = null;
        if (isDictionary && isBulk)
        {
            valueSettersType = typeof(List<Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string>>);
            valueSettersExpr = Expression.Parameter(valueSettersType, "valueSetters");
        }
        var isEntityType = !isDictionary && whereObjType.IsEntityType(out _);
        ParameterExpression typedWhereObjExpr = null;
        if (isDictionary || isEntityType || isBulk)
        {
            typedWhereObjExpr = Expression.Variable(whereObjType, isDictionary ? "dict" : "typedWhereObj");
            blockParameters.Add(typedWhereObjExpr);
        }

        //builder.Append($"{headSql} FROM {ormProvider.GetTableName(tableName)} {tailSql}");
        string fixedHeadSql = null;
        if (!string.IsNullOrEmpty(headSql))
        {
            string tableName = ormProvider.GetTableName(entityMapper.TableName);
            fixedHeadSql = $"{headSql} FROM {tableName} WHERE ";
        }
        if (isInExpr) fixedHeadSql += $"{ormProvider.GetFieldName(entityMapper.KeyMembers[0].FieldName)} IN (";
        if (!string.IsNullOrEmpty(fixedHeadSql))
            blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, Expression.Constant(fixedHeadSql)));

        ParameterExpression indexExpr = null;
        ParameterExpression enumeratorExpr = null;
        List<Expression> myBlockBodies = blockBodies;
        List<Expression> loopBodies = null;
        var breakLabel = Expression.Label();
        Expression myWhereObjExpr = whereObjExpr;

        if (isBulk)
        {
            indexExpr = Expression.Variable(typeof(int), "index");
            enumeratorExpr = Expression.Variable(typeof(IEnumerator), "enumerator");
            loopBodies = new List<Expression>();
            blockParameters.AddRange([indexExpr, enumeratorExpr]);

            //var index = 0;
            //var enumerator = dict.GetEnumerator();
            blockBodies.Add(Expression.Assign(indexExpr, Expression.Constant(0)));
            methodInfo = typeof(IEnumerable).GetMethod(nameof(IEnumerable.GetEnumerator));
            var enumerableExpr = Expression.TypeAs(whereObjExpr, typeof(IEnumerable));
            blockBodies.Add(Expression.Assign(enumeratorExpr, Expression.Call(enumerableExpr, methodInfo)));

            //if(!enumerator.MoveNext())
            //  break;
            methodInfo = typeof(IEnumerator).GetMethod(nameof(IEnumerator.MoveNext));
            var ifFalseExpr = Expression.IsFalse(Expression.Call(enumeratorExpr, methodInfo));
            loopBodies.Add(Expression.IfThen(ifFalseExpr, Expression.Break(breakLabel)));

            //var typedWhereObj = enumerator.Current as TType;
            var currentExpr = Expression.Property(enumeratorExpr, nameof(IEnumerator.Current));
            myWhereObjExpr = currentExpr;
            loopBodies.Add(Expression.Assign(typedWhereObjExpr, Expression.Convert(currentExpr, whereObjType)));

            // if (index > 0) builder.Append(jointMark);
            var greaterThanExpr = Expression.GreaterThan(indexExpr, Expression.Constant(0));
            var jointMark = isInExpr ? "," : " OR ";
            var addJointMarkExpr = Expression.Call(builderExpr, appendMethodInfo, Expression.Constant(jointMark));
            loopBodies.Add(Expression.IfThen(greaterThanExpr, addJointMarkExpr));
            myBlockBodies = loopBodies;
        }
        else if (typedWhereObjExpr != null)
            blockBodies.Add(Expression.Assign(typedWhereObjExpr, Expression.Convert(whereObjExpr, whereObjType)));

        if (isDictionary && isUseKey && !isBulk || !isDictionary)
        {
            //实体、单值场景或是ById字典场景
            Dictionary<string, MemberInfo> targetMemberInfos = null;
            if (!isDictionary)
            {
                if (isEntityType) targetMemberInfos = whereObjType.GetMembers(BindingFlags.Public | BindingFlags.Instance)
                    .Where(f => f.MemberType == MemberTypes.Property || f.MemberType == MemberTypes.Field).ToDictionary(f => f.Name.ToLower(), f => f);
                else if (!(isUseKey && entityMapper.KeyMembers.Count == 1))
                    throw new NotSupportedException("不支持非单主键字段的业务场景");
            }

            var index = 0;
            var hasSuffix = isMultiple || isBulk;
            var ormProviderExpr = Expression.Variable(typeof(IOrmProvider), "ormProvider");
            blockParameters.Add(ormProviderExpr);
            blockBodies.Add(Expression.Assign(ormProviderExpr, Expression.Property(dbContextExpr, nameof(DbContext.OrmProvider))));

            var filterMemberMappers = isUseKey ? entityMapper.KeyMembers : entityMapper.MemberMaps;
            foreach (var memberMapper in filterMemberMappers)
            {
                ParameterExpression itemKeyExpr = null;
                MemberInfo targetMemberInfo = null;
                if (memberMapper.IsIgnore || memberMapper.IsNavigation)
                    continue;

                var lowerMemberName = memberMapper.MemberName.ToLower();
                if (isDictionary)
                {
                    //if(!dict.TryGetKeyIgnoreCase(targetMemberInfo.Name.ToLower(),out var itemKey))
                    //  throw new KeyNotFoundException($"字典参数中{parametersType.FullName}缺少Key:{memberMapper.MemberName}的成员");
                    itemKeyExpr = Expression.Variable(typeof(string), $"{memberMapper.MemberName.ToCamel()}ItemKey");
                    blockParameters.Add(itemKeyExpr);
                    var lowerMemberNameExpr = Expression.Constant(lowerMemberName);
                    methodInfo = typeof(Extensions).GetMethod(nameof(Extensions.TryGetKeyIgnoreCase));
                    var isContainsKeyExpr = Expression.Call(methodInfo, typedWhereObjExpr, lowerMemberNameExpr, itemKeyExpr);
                    var exception = new KeyNotFoundException($"字典参数中{whereObjType.FullName}缺少Key:{memberMapper.MemberName}的成员");
                    myBlockBodies.Add(Expression.IfThen(Expression.IsFalse(isContainsKeyExpr), Expression.Throw(Expression.Constant(exception))));
                }
                else
                {
                    if (isEntityType && !targetMemberInfos.TryGetValue(lowerMemberName, out targetMemberInfo))
                    {
                        if (!isUseKey) continue;
                        throw new KeyNotFoundException($"参数类型{whereObjType.FullName}缺少{memberMapper.MemberName}的成员");
                    }
                }

                var memberNameExpr = Expression.Constant(memberMapper.MemberName);
                Expression myParameterNameExpr = Expression.Constant(ormProvider.ParameterPrefix + (isWithKey ? "k" : "") + memberMapper.MemberName);
                if (hasSuffix)
                {
                    var parameterNameExpr = Expression.Variable(typeof(string), memberMapper.MemberName.ToCamel() + "Name");
                    blockParameters.Add(parameterNameExpr);

                    Expression suffixExpr = Expression.Property(dbParametersExpr, countProperty);
                    suffixExpr = Expression.Call(suffixExpr, typeof(int).GetMethod(nameof(int.ToString), Type.EmptyTypes));
                    myParameterNameExpr = Expression.Call(concatMethodInfo, myParameterNameExpr, suffixExpr);
                    myBlockBodies.Add(Expression.Assign(parameterNameExpr, myParameterNameExpr));
                    myParameterNameExpr = parameterNameExpr;
                }

                Expression contentExpr = null;
                if (isInExpr) contentExpr = myParameterNameExpr;
                else
                {
                    contentExpr = Expression.Constant($"{ormProvider.GetFieldName(memberMapper.FieldName)}=");
                    contentExpr = Expression.Call(concatMethodInfo, contentExpr, myParameterNameExpr);
                }
                if (index > 0) myBlockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, Expression.Constant(" AND ")));
                myBlockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, contentExpr));

                Expression fieldValueExpr = null;
                Type fieldValueType = null;
                if (isDictionary)
                {
                    fieldValueExpr = Expression.Property(typedWhereObjExpr, dictItemPropertyInfo, itemKeyExpr);
                    fieldValueType = typeof(object);
                }
                else if (isEntityType)
                {
                    fieldValueExpr = Expression.PropertyOrField(typedWhereObjExpr, targetMemberInfo.Name);
                    fieldValueType = targetMemberInfo.GetMemberType();
                }
                else
                {
                    //比较时使用数据库映射类型，赋值时使用原始包装的object类型，减少一次object拆箱装箱
                    fieldValueExpr = myWhereObjExpr;
                    fieldValueType = whereObjType;
                }

                AddMemberValueParameter(dbContext, dbParametersExpr, ormProviderExpr, fieldValueType,
                    myParameterNameExpr, fieldValueExpr, memberMapper, blockParameters, myBlockBodies);
                index++;
            }
            if (index <= 0) throw new Exception($"没有找到where条件语句");
        }
        else if (isBulk)
        {
            //批量字典ByIds,Bys场景
            var loopIndexExpr = Expression.Variable(typeof(int), "loopIndex");
            var countExpr = Expression.Variable(typeof(int), "count");
            var myLoopBodies = new List<Expression>();
            blockParameters.AddRange([loopIndexExpr, countExpr]);
            var myBreakLabel = Expression.Label();

            //var loopIndex = 0;
            //var count = valueSetters.Count;
            loopBodies.Add(Expression.Assign(indexExpr, Expression.Constant(0)));
            loopBodies.Add(Expression.Assign(countExpr, Expression.Property(valueSettersExpr, "Count")));

            //if(loopIndex>=count)
            //  break;
            var greaterThanExpr = Expression.GreaterThanOrEqual(loopIndexExpr, countExpr);
            myLoopBodies.Add(Expression.IfThen(greaterThanExpr, Expression.Break(myBreakLabel)));

            //var valueSetter = valueSetters[loopIndex];
            //var suffix = dbParameters.Count.ToString();
            //valueSetter.Invoke(dbParameters, builder, dict, suffix);
            //loopIndex++;
            Expression suffixExpr = Expression.Property(dbParametersExpr, countProperty);
            suffixExpr = Expression.Call(suffixExpr, typeof(int).GetMethod(nameof(int.ToString), Type.EmptyTypes));
            var itemProperyInfo = valueSettersType.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.GetIndexParameters().Length == 1 && p.GetIndexParameters()[0].ParameterType == typeof(int)).First();
            var valueSetterExpr = Expression.Property(valueSettersExpr, itemProperyInfo, loopIndexExpr);

            myLoopBodies.Add(Expression.Invoke(valueSetterExpr, dbParametersExpr, builderExpr, typedWhereObjExpr, suffixExpr));
            myLoopBodies.Add(Expression.AddAssign(loopIndexExpr, Expression.Constant(1)));
            loopBodies.Add(Expression.Loop(Expression.Block(myLoopBodies), myBreakLabel));
        }
        else
        {
            //By字典场景
            indexExpr = Expression.Variable(typeof(int), "index");
            enumeratorExpr = Expression.Variable(typeof(IEnumerator<KeyValuePair<string, object>>), "enumerator");
            var itemKeyExpr = Expression.Variable(typeof(string), "itemKey");
            var itemValueExpr = Expression.Variable(typeof(object), "itemValue");
            var memberMapperExpr = Expression.Variable(typeof(MemberMap), "memberMapper");
            var entityMapperExpr = Expression.Constant(entityMapper);
            var ormProviderExpr = Expression.Variable(typeof(IOrmProvider), "ormProvider");

            blockParameters.AddRange([ormProviderExpr, indexExpr, enumeratorExpr, itemKeyExpr, itemValueExpr, memberMapperExpr]);
            blockBodies.Add(Expression.Assign(ormProviderExpr, Expression.Property(dbContextExpr, nameof(DbContext.OrmProvider))));
            var continueLabel = Expression.Label();

            //var index = 0;
            //var enumerator = dict.GetEnumerator();
            blockBodies.Add(Expression.Assign(indexExpr, Expression.Constant(0)));
            methodInfo = typeof(IEnumerable<KeyValuePair<string, object>>).GetMethod("GetEnumerator");
            blockBodies.Add(Expression.Assign(enumeratorExpr, Expression.Call(typedWhereObjExpr, methodInfo)));

            //if(!enumerator.MoveNext())
            //  break;
            loopBodies = new List<Expression>();
            methodInfo = typeof(IEnumerator).GetMethod(nameof(IEnumerator.MoveNext));
            var ifFalseExpr = Expression.IsFalse(Expression.Call(enumeratorExpr, methodInfo));
            loopBodies.Add(Expression.IfThen(ifFalseExpr, Expression.Break(breakLabel)));

            //var itemKey = enumerator.Current.Key;
            //var fieldValue = enumerator.Current.Value;          
            var currentExpr = Expression.Property(enumeratorExpr, nameof(IEnumerator.Current));
            loopBodies.Add(Expression.Assign(itemKeyExpr, Expression.Property(currentExpr, nameof(KeyValuePair<string, object>.Key))));
            loopBodies.Add(Expression.Assign(itemValueExpr, Expression.Property(currentExpr, nameof(KeyValuePair<string, object>.Value))));

            //if(!entityMapper.TryGetMemberMap(itemKey, out var memberMapper)
            //  || memberMapper.IsIgnore || memberMapper.IsNavigation) continue;
            methodInfo = typeof(EntityMap).GetMethod(nameof(EntityMap.TryGetMemberMap));
            Expression isContinueExpr = Expression.IsFalse(Expression.Call(entityMapperExpr, methodInfo, itemKeyExpr));
            isContinueExpr = Expression.Property(memberMapperExpr, nameof(MemberMap.IsIgnore));
            isContinueExpr = Expression.OrElse(isContinueExpr, Expression.Property(memberMapperExpr, nameof(MemberMap.IsNavigation)));
            loopBodies.Add(Expression.IfThen(isContinueExpr, Expression.Continue(continueLabel)));

            //if(index > 0) builder.Append(" AND ");
            if (isMultiKeys)
            {
                var greaterThenExpr = Expression.GreaterThan(indexExpr, Expression.Constant(0));
                var appendExpr = Expression.Call(builderExpr, appendMethodInfo, Expression.Constant(" AND "));
                loopBodies.Add(Expression.IfThen(greaterThenExpr, appendExpr));
            }
            var parameterNameExpr = Expression.Variable(typeof(string));
            blockParameters.Add(parameterNameExpr);

            //var parameterName = $"{ormProvider.ParameterPrefix}{(isWithKey ? "k" : "")}{memberMapper.MemberName}";
            Expression myParameterNameExpr = Expression.Constant(ormProvider.ParameterPrefix + (isWithKey ? "k" : ""));
            var memberNameExpr = Expression.Property(memberMapperExpr, nameof(MemberMap.MemberName));
            if (isMultiple)
            {
                //var parameterName = $"{ormProvider.ParameterPrefix}{(isWithKey ? "k" : "")}{memberMapper.MemberName}{dbParameters.Count}";
                methodInfo = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string), typeof(string)]);
                Expression suffixExpr = Expression.Property(dbParametersExpr, countProperty);
                suffixExpr = Expression.Call(suffixExpr, typeof(int).GetMethod(nameof(int.ToString), Type.EmptyTypes));
                myParameterNameExpr = Expression.Call(methodInfo, myParameterNameExpr, memberNameExpr, suffixExpr);
            }
            else myParameterNameExpr = Expression.Call(concatMethodInfo, myParameterNameExpr, memberNameExpr);
            loopBodies.Add(Expression.Assign(parameterNameExpr, myParameterNameExpr));

            //builder.Append($"{ormProvider.GetFieldName(memberMapper.FieldName)}=@ParameterName");
            methodInfo = typeof(IOrmProvider).GetMethod(nameof(IOrmProvider.GetFieldName));
            Expression fieldNameExpr = Expression.Property(memberMapperExpr, nameof(MemberMap.FieldName));
            fieldNameExpr = Expression.Call(ormProviderExpr, methodInfo, fieldNameExpr);
            methodInfo = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string), typeof(string)]);
            var sqlExpr = Expression.Call(concatMethodInfo, fieldNameExpr, Expression.Constant("="), parameterNameExpr);
            loopBodies.Add(Expression.Call(builderExpr, appendMethodInfo, sqlExpr));
            AddValueParameter(dbContext, dbContextExpr, dbParametersExpr, ormProviderExpr, parameterNameExpr, currentExpr, memberMapperExpr, loopBodies);
        }

        if (isBulk)
        {
            //index++;
            loopBodies.Add(Expression.AddAssign(indexExpr, Expression.Constant(1)));
            blockBodies.Add(Expression.Loop(Expression.Block(loopBodies), breakLabel));
            if (isInExpr) blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, Expression.Constant(")")));
        }
        if (!string.IsNullOrEmpty(tailSql))
            blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, Expression.Constant(tailSql)));

        methodInfo = typeof(StringBuilder).GetMethod(nameof(StringBuilder.ToString), Type.EmptyTypes);
        var returnExpr = Expression.Call(builderExpr, methodInfo);
        var resultLabelExpr = Expression.Label(typeof(string));
        blockBodies.Add(Expression.Return(resultLabelExpr, returnExpr));
        blockBodies.Add(Expression.Label(resultLabelExpr, Expression.Default(typeof(string))));

        if (isDictionary && isBulk) commandInitializer = Expression.Lambda<Func<IDataParameterCollection, List<Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string>>, DbContext, object, string>>(
            Expression.Block(blockParameters, blockBodies), dbParametersExpr, valueSettersExpr, dbContextExpr, whereObjExpr).Compile();
        else commandInitializer = Expression.Lambda<Func<IDataParameterCollection, DbContext, object, string>>(
            Expression.Block(blockParameters, blockBodies), dbParametersExpr, dbContextExpr, whereObjExpr).Compile();
        return commandInitializer;
    }
    private static List<Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string>> BuildBulkDictKeysValueSetters(DbContext dbContext, Type entityType, IDictionary<string, object> dict)
    {
        var valueSetters = new List<Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string>>();
        int index = 0;
        var entityMapper = dbContext.EntityMapProvider.GetEntityMap(entityType);
        var ormProvider = dbContext.OrmProvider;
        foreach (var memberMapper in entityMapper.KeyMembers)
        {
            if (!dict.TryGetKeyIgnoreCase(memberMapper.MemberName.ToLower(), out var itemKey))
                throw new ArgumentException($"字典参数whereObjs缺少实体表{entityMapper.EntityType.FullName}主键成员{memberMapper.MemberName}");

            Func<IDictionary<string, object>, object> valueGetter = null;
            if (memberMapper.TypeHandler != null)
                valueGetter = insertObj => memberMapper.TypeHandler.ToFieldValue(insertObj[itemKey]);
            else
            {
                var targetType = memberMapper.MappedTargetType;
                var fieldValueType = dict[itemKey].GetType();
                if (fieldValueType.ToUnderlyingType() != targetType)
                {
                    var myValueGetter = ormProvider.GetParameterValueGetter(fieldValueType, targetType, !memberMapper.IsRequired, dbContext.Options);
                    valueGetter = insertObj => myValueGetter.Invoke(insertObj[itemKey]);
                }
                else valueGetter = insertObj => insertObj[itemKey];
            }
            Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string> valueSetter = null;
            if (index > 0)
            {
                valueSetter = (dbParameters, builder, insertObj, suffix) =>
                {
                    var fieldValue = valueGetter.Invoke(insertObj);
                    var parameterName = $"{ormProvider.ParameterPrefix}{memberMapper.MemberName}{suffix}";
                    builder.Append(parameterName);
                    dbParameters.Add(ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue));
                };
            }
            else
            {
                valueSetter = (dbParameters, builder, insertObj, suffix) =>
                {
                    var fieldValue = valueGetter.Invoke(insertObj);
                    var parameterName = $"{ormProvider.ParameterPrefix}{memberMapper.MemberName}{suffix}";
                    builder.Append(',');
                    builder.Append(parameterName);
                    dbParameters.Add(ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue));
                };
            }
            valueSetters.Add(valueSetter);
            index++;
        }
        return valueSetters;
    }

    public static object BuildTypedCommandInitializer(DbContext dbContext, Type entityType, Type parameterType, int commandType, bool isFunc, bool hasIdentity, List<string> onlyFields, List<string> ignoreFields)
    {
        //commandType : 1=Insert, 2=Update, 3=InsertAndUpdate
        var hasOnlyFields = onlyFields != null && onlyFields.Count > 0;
        var hasIgnoreFields = ignoreFields != null && ignoreFields.Count > 0;
        var onlyFieldsKey = hasOnlyFields ? string.Join("-", onlyFields) : "";
        var ignoreFieldsKey = hasIgnoreFields ? string.Join("-", ignoreFields) : "";
        var cacheKey = HashCode.Combine(dbContext.OrmProvider.OrmProviderType, dbContext.EntityMapProvider, entityType, parameterType, isFunc, hasIdentity, onlyFieldsKey, ignoreFieldsKey);
        var commandInitializerCache = commandType switch
        {
            1 => createWithCommandInitializerCache,
            2 => updateWithCommandInitializerCache,
            _ => createOrUpdateWithCommandInitializerCache
        };
        var typedCommandInitializerCache = commandInitializerCache.GetOrAdd(entityType, f => new());
        return typedCommandInitializerCache.GetOrAdd(cacheKey, f =>
        {
            var dbParametersExpr = Expression.Parameter(typeof(IDataParameterCollection), "dbParameters");
            var dbContextExpr = Expression.Parameter(typeof(DbContext), "dbContext");
            var parameterExpr = Expression.Parameter(typeof(object), "parameter");
            var blockParameters = new List<ParameterExpression>();
            var blockBodies = new List<Expression>();

            var fieldBuilderExpr = Expression.Variable(typeof(StringBuilder), "fieldBuilder");
            var typedParameterExpr = Expression.Variable(parameterType, "typedParameterObj");
            var ormProviderExpr = Expression.Variable(typeof(IOrmProvider), "ormProvider");
            blockParameters.AddRange([typedParameterExpr, ormProviderExpr]);
            blockBodies.Add(Expression.Assign(typedParameterExpr, Expression.Convert(parameterExpr, parameterType)));
            blockBodies.Add(Expression.Assign(ormProviderExpr, Expression.Property(dbContextExpr, nameof(DbContext.OrmProvider))));

            var ormProvider = dbContext.OrmProvider;
            var entityMapper = dbContext.EntityMapProvider.GetEntityMap(entityType);

            MethodInfo methodInfo = null;
            var appendMethodInfo = typeof(StringBuilder).GetMethod(nameof(StringBuilder.Append), [typeof(string)]);
            var concatMethodInfo = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)]);

            ParameterExpression valueOrWhereBuilderExpr = null;
            if (commandType == 1)
            {
                if (isFunc)
                {
                    valueOrWhereBuilderExpr = Expression.Variable(typeof(StringBuilder), "valueBuilder");
                    blockParameters.AddRange([fieldBuilderExpr, valueOrWhereBuilderExpr]);
                    var constructor = typeof(StringBuilder).GetConstructor(Type.EmptyTypes);
                    blockBodies.Add(Expression.Assign(fieldBuilderExpr, Expression.New(constructor)));
                    blockBodies.Add(Expression.Assign(valueOrWhereBuilderExpr, Expression.New(constructor)));

                    var headSql = $"INSERT INTO {ormProvider.GetTableName(entityMapper.TableName)} (";
                    blockBodies.Add(Expression.Call(fieldBuilderExpr, appendMethodInfo, Expression.Constant(headSql)));
                    blockBodies.Add(Expression.Call(valueOrWhereBuilderExpr, appendMethodInfo, Expression.Constant(") VALUES (")));
                }
                else valueOrWhereBuilderExpr = Expression.Parameter(typeof(StringBuilder), "valueBuilder");
            }
            else if (isFunc)
            {
                valueOrWhereBuilderExpr = Expression.Parameter(typeof(StringBuilder), "valueBuilder");
                blockParameters.AddRange([fieldBuilderExpr, valueOrWhereBuilderExpr]);
                var constructor = typeof(StringBuilder).GetConstructor(Type.EmptyTypes);
                blockBodies.Add(Expression.Assign(fieldBuilderExpr, Expression.New(constructor)));
                blockBodies.Add(Expression.Assign(valueOrWhereBuilderExpr, Expression.New(constructor)));

                var headSql = $"UPDATE {ormProvider.GetTableName(entityMapper.TableName)} SET ";
                blockBodies.Add(Expression.Call(fieldBuilderExpr, appendMethodInfo, Expression.Constant(headSql)));
                blockBodies.Add(Expression.Call(valueOrWhereBuilderExpr, appendMethodInfo, Expression.Constant(" WHERE ")));
            }

            int index = 0, whereIndex = 0;
            var targetMemberInfos = parameterType.GetMembers(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.MemberType == MemberTypes.Property || f.MemberType == MemberTypes.Field).ToList();

            foreach (var memberMapper in entityMapper.MemberMaps)
            {
                if (!targetMemberInfos.TryFind(memberMapper.MemberName, out var memberInfo))
                    continue;
                if (memberMapper.IsIgnore || memberMapper.IsNavigation || memberMapper.IsRowVersion
                   || (commandType == 1 && (memberMapper.IsIgnoreInsert || memberMapper.IsAutoIncrement))
                   || (commandType == 2 && memberMapper.IsIgnoreUpdate))
                    continue;
                if (hasOnlyFields && !onlyFields.Contains(memberMapper.MemberName.ToLower()))
                    continue;
                if (hasIgnoreFields && ignoreFields.Contains(memberMapper.MemberName.ToLower()))
                    continue;
                //Insert And Update场景，直接使用p+MemberName作为参数名，防止重名
                var parameterName = ormProvider.ParameterPrefix + (commandType == 3 ? "p" : "") + memberMapper.MemberName;
                var parameterNameExpr = Expression.Constant(parameterName);
                if (commandType == 1)
                {
                    var addExpr1 = Expression.Call(fieldBuilderExpr, appendMethodInfo, Expression.Constant(","));
                    var addExpr2 = Expression.Call(valueOrWhereBuilderExpr, appendMethodInfo, Expression.Constant(","));
                    if (index > 0) blockBodies.AddRange([addExpr1, addExpr2]);
                    else
                    {
                        var countExpr = Expression.Property(dbParametersExpr, typeof(ICollection).GetProperty(nameof(ICollection.Count)));
                        var greaterExpr = Expression.GreaterThan(countExpr, Expression.Constant(0));
                        blockBodies.Add(Expression.IfThen(greaterExpr, Expression.Block([addExpr1, addExpr2])));
                    }
                    var fieldNameExpr = Expression.Constant(ormProvider.GetFieldName(memberMapper.FieldName));
                    blockBodies.Add(Expression.Call(fieldBuilderExpr, appendMethodInfo, fieldNameExpr));
                    blockBodies.Add(Expression.Call(valueOrWhereBuilderExpr, appendMethodInfo, parameterNameExpr));
                    index++;
                }
                else
                {
                    var setSqlExpr = Expression.Constant($"{ormProvider.GetFieldName(memberMapper.FieldName)}={parameterName}");
                    if (isFunc)
                    {
                        if (memberMapper.IsKey)
                        {
                            if (whereIndex > 0) blockBodies.Add(Expression.Call(valueOrWhereBuilderExpr, appendMethodInfo, Expression.Constant(" AND ")));
                            blockBodies.Add(Expression.Call(valueOrWhereBuilderExpr, appendMethodInfo, setSqlExpr));
                            whereIndex++;
                        }
                        else
                        {
                            if (index > 0) blockBodies.Add(Expression.Call(fieldBuilderExpr, appendMethodInfo, Expression.Constant(",")));
                            blockBodies.Add(Expression.Call(fieldBuilderExpr, appendMethodInfo, setSqlExpr));
                            index++;
                        }
                    }
                    else
                    {
                        var addExpr = Expression.Call(fieldBuilderExpr, appendMethodInfo, Expression.Constant(","));
                        if (index > 0) blockBodies.Add(addExpr);
                        else if (commandType == 2)
                        {
                            var countExpr = Expression.Property(dbParametersExpr, typeof(ICollection).GetProperty(nameof(ICollection.Count)));
                            var greaterExpr = Expression.GreaterThan(countExpr, Expression.Constant(0));
                            blockBodies.Add(Expression.IfThen(greaterExpr, addExpr));
                        }
                        blockBodies.Add(Expression.Call(fieldBuilderExpr, appendMethodInfo, setSqlExpr));
                        index++;
                    }
                }

                var parameterType = memberInfo.GetMemberType();
                var parameterValueExpr = Expression.PropertyOrField(typedParameterExpr, memberInfo.Name);
                AddMemberValueParameter(dbContext, dbParametersExpr, ormProviderExpr, parameterType,
                    parameterNameExpr, parameterValueExpr, memberMapper, blockParameters, blockBodies);
            }
            if (index <= 0) throw new Exception($"没有找到{(commandType == 1 ? "插入" : "更新")}语句");
            if (isFunc)
            {
                methodInfo = typeof(StringBuilder).GetMethod(nameof(StringBuilder.ToString), Type.EmptyTypes);
                if (commandType == 1)
                {
                    blockBodies.Add(Expression.Call(valueOrWhereBuilderExpr, appendMethodInfo, Expression.Constant(")")));
                    if (hasIdentity)
                    {
                        if (entityMapper.KeyMembers == null || entityMapper.KeyMembers.Count == 0)
                            throw new InvalidOperationException($"实体表{entityMapper.EntityType.FullName}不包含任何主键信息");
                        if (!entityMapper.KeyMembers[0].IsAutoIncrement)
                            throw new InvalidOperationException($"实体表{entityMapper.EntityType.FullName}主键{entityMapper.KeyMembers[0].FieldName}不是自增长字段");

                        var keyFieldName = ormProvider.GetFieldName(entityMapper.KeyMembers[0].FieldName);
                        var tailSql = ormProvider.GetIdentitySql(keyFieldName);
                        blockBodies.Add(Expression.Call(valueOrWhereBuilderExpr, appendMethodInfo, Expression.Constant(tailSql)));
                    }
                    blockBodies.Add(Expression.Call(fieldBuilderExpr, appendMethodInfo, Expression.Call(valueOrWhereBuilderExpr, methodInfo)));
                }
                else blockBodies.Add(Expression.Call(fieldBuilderExpr, appendMethodInfo, Expression.Call(valueOrWhereBuilderExpr, methodInfo)));

                var returnExpr = Expression.Call(fieldBuilderExpr, methodInfo);
                var resultLabelExpr = Expression.Label(typeof(string));
                blockBodies.Add(Expression.Return(resultLabelExpr, returnExpr));
                blockBodies.Add(Expression.Label(resultLabelExpr, Expression.Default(typeof(string))));
            }

            if (isFunc) return Expression.Lambda<Func<IDataParameterCollection, DbContext, object, string>>(
                Expression.Block(blockParameters, blockBodies), dbParametersExpr, dbContextExpr, parameterExpr).Compile();
            if (commandType == 1) return Expression.Lambda<Action<IDataParameterCollection, StringBuilder, StringBuilder, DbContext, object>>(
                Expression.Block(blockParameters, blockBodies), dbParametersExpr, fieldBuilderExpr, valueOrWhereBuilderExpr, dbContextExpr, parameterExpr).Compile();
            else return Expression.Lambda<Action<IDataParameterCollection, StringBuilder, DbContext, object>>(
                Expression.Block(blockParameters, blockBodies), dbParametersExpr, fieldBuilderExpr, dbContextExpr, parameterExpr).Compile();
        });
    }
    public static object BuildTypedBulkCommandInitializer(DbContext dbContext, Type entityType, Type parameterType, int commandType, List<string> onlyFields, List<string> ignoreFields)
    {
        var hasOnlyFields = onlyFields != null && onlyFields.Count > 0;
        var hasIgnoreFields = ignoreFields != null && ignoreFields.Count > 0;
        var onlyFieldsKey = hasOnlyFields ? string.Join("-", onlyFields) : "";
        var ignoreFieldsKey = hasIgnoreFields ? string.Join("-", ignoreFields) : "";
        var hasFilterFields = hasOnlyFields || hasIgnoreFields;
        var cacheKey = HashCode.Combine(dbContext.OrmProvider.OrmProviderType, dbContext.EntityMapProvider, entityType, parameterType, onlyFieldsKey, ignoreFieldsKey);
        var commandInitializerCache = commandType switch
        {
            1 => createWithBulkCommandInitializerCache,
            2 => updateWithBulkCommandInitializerCache,
            _ => createOrUpdateWithBulkCommandInitializerCache
        };
        var typedCommandInitializerCache = commandInitializerCache.GetOrAdd(entityType, f => new());
        return typedCommandInitializerCache.GetOrAdd(cacheKey, f =>
        {
            var dbParametersExpr = Expression.Parameter(typeof(IDataParameterCollection), "dbParameters");
            var builderExpr = Expression.Parameter(typeof(StringBuilder), "builder");
            var dbContextExpr = Expression.Parameter(typeof(DbContext), "dbContext");
            var parameterExpr = Expression.Parameter(typeof(object), "parameter");
            var headSqlExpr = Expression.Parameter(typeof(string), "headSql");
            var tailSqlExpr = Expression.Parameter(typeof(string), "tailSql");
            var suffixExpr = Expression.Parameter(typeof(string), "suffix");
            var blockParameters = new List<ParameterExpression>();
            var blockBodies = new List<Expression>();

            var typedParameterExpr = Expression.Variable(parameterType, "typedParameterObj");
            var ormProviderExpr = Expression.Variable(typeof(IOrmProvider), "ormProvider");
            blockParameters.AddRange([typedParameterExpr, ormProviderExpr]);
            blockBodies.Add(Expression.Assign(typedParameterExpr, Expression.Convert(parameterExpr, parameterType)));
            blockBodies.Add(Expression.Assign(ormProviderExpr, Expression.Property(dbContextExpr, nameof(DbContext.OrmProvider))));

            ParameterExpression whereBuilderExpr = null;
            StringBuilder headSqlBuilder = null;
            if (commandType == 1) headSqlBuilder = new StringBuilder();
            else
            {
                whereBuilderExpr = Expression.Variable(typeof(StringBuilder), "whereBuilder");
                blockParameters.Add(whereBuilderExpr);
                var constructor = typeof(StringBuilder).GetConstructor([typeof(string)]);
                var newExpr = Expression.New(constructor, Expression.Constant(" WHERE "));
                blockBodies.Add(Expression.Assign(whereBuilderExpr, newExpr));
            }

            MethodInfo methodInfo = null;
            var memberInfos = parameterType.GetMembers(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.MemberType == MemberTypes.Property || f.MemberType == MemberTypes.Field).ToList();
            var ormProvider = dbContext.OrmProvider;
            var entityMapper = dbContext.EntityMapProvider.GetEntityMap(entityType);
            var appendMethodInfo = typeof(StringBuilder).GetMethod(nameof(StringBuilder.Append), [typeof(string)]);
            var concatMethodInfo = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)]);

            int index = 0, whereIndex = 0;
            blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, headSqlExpr));
            foreach (var memberMapper in entityMapper.MemberMaps)
            {
                if (!memberInfos.TryFind(memberMapper.MemberName, out var memberInfo))
                    continue;
                if (memberMapper.IsIgnore || memberMapper.IsNavigation || memberMapper.IsRowVersion
                   || (commandType == 1 && (memberMapper.IsIgnoreInsert || memberMapper.IsAutoIncrement))
                   || (commandType == 2 && memberMapper.IsIgnoreUpdate))
                    continue;
                if (hasOnlyFields && !onlyFields.Contains(memberMapper.MemberName))
                    continue;
                if (hasIgnoreFields && ignoreFields.Contains(memberMapper.MemberName))
                    continue;

                var parameterName = ormProvider.ParameterPrefix + (commandType == 2 && memberMapper.IsKey ? "k" : "") + memberMapper.MemberName;
                var parameterNameExpr = Expression.Variable(typeof(string), $"paramName{index}");
                blockParameters.Add(parameterNameExpr);
                var myParameterNameExpr = Expression.Call(concatMethodInfo, Expression.Constant(parameterName), suffixExpr);
                blockBodies.Add(Expression.Assign(parameterNameExpr, myParameterNameExpr));

                if (commandType == 1)
                {
                    if (index > 0)
                    {
                        headSqlBuilder.Append(',');
                        blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, Expression.Constant(",")));
                    }
                    var fieldName = ormProvider.GetFieldName(memberMapper.FieldName);
                    headSqlBuilder.Append(fieldName);
                    blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, parameterNameExpr));
                    index++;
                }
                else
                {
                    var setPartExpr = Expression.Constant($"{ormProvider.GetFieldName(memberMapper.FieldName)}=");
                    if (memberMapper.IsKey)
                    {
                        if (whereIndex > 0) blockBodies.Add(Expression.Call(whereBuilderExpr, appendMethodInfo, Expression.Constant(" AND ")));
                        blockBodies.Add(Expression.Call(whereBuilderExpr, appendMethodInfo, setPartExpr));
                        blockBodies.Add(Expression.Call(whereBuilderExpr, appendMethodInfo, parameterNameExpr));
                        whereIndex++;
                    }
                    else
                    {
                        if (index > 0) blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, Expression.Constant(",")));
                        blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, setPartExpr));
                        blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, parameterNameExpr));
                        index++;
                    }
                }

                var fieldValueExpr = Expression.Variable(typeof(object), $"{memberMapper.MemberName.ToCamel()}Value");
                blockParameters.Add(fieldValueExpr);

                var parameterType = memberInfo.GetMemberType();
                var parameterValueExpr = Expression.PropertyOrField(typedParameterExpr, memberInfo.Name);
                AddMemberValueParameter(dbContext, dbParametersExpr, ormProviderExpr, parameterType,
                    parameterNameExpr, parameterValueExpr, memberMapper, blockParameters, blockBodies);
            }
            if (index <= 0) throw new Exception($"没有找到{(commandType == 1 ? "插入" : "更新")}语句");
            if (commandType == 2)
            {
                if (whereIndex <= 0) throw new Exception($"没有找到Where更新语句");
                methodInfo = typeof(StringBuilder).GetMethod(nameof(StringBuilder.ToString), Type.EmptyTypes);
                blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, Expression.Call(whereBuilderExpr, methodInfo)));
            }
            blockBodies.Add(Expression.Call(builderExpr, appendMethodInfo, tailSqlExpr));

            if (commandType == 1)
            {
                var headSql = headSqlBuilder.ToString();
                return (headSql, Expression.Lambda<Action<IDataParameterCollection, StringBuilder, DbContext, string, string, object, string>>(
                Expression.Block(blockParameters, blockBodies), dbParametersExpr, builderExpr, dbContextExpr, headSqlExpr, tailSqlExpr, parameterExpr, suffixExpr).Compile());
            }
            else return Expression.Lambda<Action<IDataParameterCollection, StringBuilder, DbContext, string, string, object, string>>(
                Expression.Block(blockParameters, blockBodies), dbParametersExpr, builderExpr, dbContextExpr, headSqlExpr, tailSqlExpr, parameterExpr, suffixExpr).Compile();
        });
    }
    public static void SetShardingValues(DbContext dbContext, TableShardingInfo tableShardingInfo, Type entityType, Type parameterType, object parameter, IDictionary<string, object> shardingValues)
    {
        if (parameter is IDictionary<string, object> dict)
        {
            foreach (var memberName in tableShardingInfo.DependOnMembers)
            {
                if (!dict.TryGetKeyIgnoreCase(memberName, out var itemKey))
                    continue;
                shardingValues[memberName] = dict[itemKey];
            }
        }
        else
        {
            var entityMapProvider = dbContext.EntityMapProvider;
            var cacheKey = HashCode.Combine(entityMapProvider, tableShardingInfo, entityType, parameterType);
            (var isContainsShardingValues, var shardingValuesSetter) = shardingValuesSetters.GetOrAdd(cacheKey, f =>
            {
                var parameterExpr = Expression.Parameter(typeof(object), "parameter");
                var shardingValuesExpr = Expression.Parameter(typeof(Dictionary<string, object>), "shardingValues");

                var typedParameterExpr = Expression.Variable(parameterType, "typedParameter");
                var blockParameters = new List<ParameterExpression>() { typedParameterExpr };
                var blockBodies = new List<Expression>
                {
                    Expression.Assign(typedParameterExpr, Expression.Convert(parameterExpr, parameterType))
                };

                var dictItemPropertyInfo = typeof(IDictionary<string, object>).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .Where(p => p.GetIndexParameters().Length == 1 && p.GetIndexParameters()[0].ParameterType == typeof(string)).First();
                var methodInfo = dictItemPropertyInfo.GetSetMethod();
                var memberInfos = parameterType.GetMembers(BindingFlags.Public | BindingFlags.Instance)
                    .Where(f => f.MemberType == MemberTypes.Property || f.MemberType == MemberTypes.Field).ToList();
                bool isContiansShardingValue = false;
                foreach (var memberName in tableShardingInfo.DependOnMembers)
                {
                    MemberInfo memberInfo = null;
                    if (!memberInfos.TryFind(memberName, out memberInfo))
                        continue;
                    isContiansShardingValue = true;
                    Expression memberValueExpr = Expression.PropertyOrField(typedParameterExpr, memberInfo.Name);
                    if (memberValueExpr.Type != typeof(object))
                        memberValueExpr = Expression.Convert(memberValueExpr, typeof(object));
                    blockBodies.Add(Expression.Call(shardingValuesExpr, methodInfo, Expression.Constant(memberName), memberValueExpr));
                }
                if (!isContiansShardingValue) return (false, null);

                var bodyExpr = Expression.Block(blockParameters, blockBodies);
                var shardingValueSetter = Expression.Lambda<Action<object, IDictionary<string, object>>>(bodyExpr, parameterExpr, shardingValuesExpr).Compile();
                return (true, shardingValueSetter);
            });
            if (isContainsShardingValues)
                shardingValuesSetter.Invoke(parameter, shardingValues);
        }
    }
    public static string GetShardingTableName(DbContext dbContext, TableShardingInfo tableShardingInfo, TableUsageMode usageMode, IDictionary<string, object> shardingValues)
    {
        var fieldValues = new object[tableShardingInfo.DependOnMembers.Count];
        for (int i = 0; i < tableShardingInfo.DependOnMembers.Count; i++)
        {
            var memberName = tableShardingInfo.DependOnMembers[i];
            if (!shardingValues.TryGetValue(memberName, out var fieldValue))
                throw new Exception($"参数中缺少实体表{tableShardingInfo.EntityType.FullName}分表依赖成员{memberName}，无法确定分表，请使用UseTable/UseTableBy方法手动指定分表，或提供依赖成员{memberName}的值");
            fieldValues[i] = fieldValue;
        }
        var entityMapProvider = dbContext.EntityMapProvider;
        var entityMapper = entityMapProvider.GetEntityMap(tableShardingInfo.EntityType);
        return tableShardingInfo.Rules[usageMode].Rule.Invoke(entityMapper.TableName, fieldValues);
    }
    public static Func<object, string> BuildShardingTableNameGetter(DbContext dbContext, TableShardingInfo tableShardingInfo,
        TableUsageMode usageMode, Type entityType, Type parameterType, object parameterSample, IDictionary<string, object> shardingValues)
    {
        //批量实体或是字典参数，使用参数+字段来获取分表名
        int index = 0;
        var fieldValues = new object[tableShardingInfo.DependOnMembers.Count];
        var fieldMaps = new Dictionary<string, int>();
        var entityMapProvider = dbContext.EntityMapProvider;
        Func<object, string> result = null;
        if (parameterSample is IDictionary<string, object> dict)
        {
            var entityMapper = entityMapProvider.GetEntityMap(entityType);
            var origName = entityMapper.TableName;
            parameterType = typeof(IDictionary<string, object>);
            foreach (var memberName in tableShardingInfo.DependOnMembers)
            {
                if (shardingValues.TryGetValue(memberName, out var fieldValue))
                    fieldValues[index] = fieldValue;
                else if (dict.TryGetKeyIgnoreCase(memberName, out var itemKey))
                    fieldMaps[memberName] = index;
                else throw new ArgumentException($"参数中缺少实体表{tableShardingInfo.EntityType.FullName}分表依赖成员{memberName}，无法确定分表，请使用UseTable/UseTableBy方法手动指定分表，或提供依赖成员{memberName}的值");
                index++;
            }
            result = parameter =>
            {
                var dictParameter = parameter as IDictionary<string, object>;
                foreach (var itemKey in fieldMaps.Keys)
                {
                    var fieldIndex = fieldMaps[itemKey];
                    fieldValues[fieldIndex] = dictParameter[itemKey];
                }
                return tableShardingInfo.Rules[usageMode].Rule.Invoke(origName, fieldValues);
            };
        }
        else
        {
            var memberInfos = GetMembers(parameterType);
            foreach (var memberName in tableShardingInfo.DependOnMembers)
            {
                if (shardingValues.TryGetValue(memberName, out var fieldValue))
                    fieldValues[index] = fieldValue;
                else if (memberInfos.TryFind(memberName, out var memberInfo))
                    fieldMaps[memberName] = index;
                else throw new ArgumentException($"参数中缺少实体表{tableShardingInfo.EntityType.FullName}分表依赖成员{memberName}，无法确定分表，请使用UseTable/UseTableBy方法手动指定分表，或提供依赖成员{memberName}的值");
                index++;
            }
            var cacheKey = HashCode.Combine(entityMapProvider, tableShardingInfo, entityType, parameterType);
            var tableNameGetter = shardingTableGetters.GetOrAdd(cacheKey, f =>
            {
                var memberInfos = parameterType.GetMembers(BindingFlags.Public | BindingFlags.Instance)
                    .Where(f => f.MemberType == MemberTypes.Property || f.MemberType == MemberTypes.Field).ToList();
                var parameterExpr = Expression.Parameter(typeof(object), "parameter");
                var shardingValuesExpr = Expression.Parameter(typeof(IDictionary<string, object>), "shardingValues");
                var fieldValuesExpr = Expression.Variable(typeof(object[]), "fieldValues");
                var typedParameterExpr = Expression.Variable(parameterType, "typedParameter");

                var blockParameters = new List<ParameterExpression>() { typedParameterExpr };
                var blockBodies = new List<Expression> { Expression.Assign(typedParameterExpr, Expression.Convert(parameterExpr, parameterType)) };

                var itemPropertyInfo = typeof(List<object>).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .Where(p => p.GetIndexParameters().Length == 1 && p.GetIndexParameters()[0].ParameterType == typeof(int)).First();
                var methodInfo = itemPropertyInfo.GetSetMethod();
                int index = 0;
                foreach (var memberName in tableShardingInfo.DependOnMembers)
                {
                    if (!memberInfos.TryFind(memberName, out var memberInfo))
                        continue;

                    var memberValueExpr = Expression.PropertyOrField(typedParameterExpr, memberInfo.Name);
                    blockBodies.Add(Expression.Call(fieldValuesExpr, methodInfo, Expression.Constant(index), memberValueExpr));
                    index++;
                }
                var ruleExpr = Expression.Constant(tableShardingInfo.Rules[usageMode].Rule);
                var entityMapper = entityMapProvider.GetEntityMap(entityType);
                var origNameExpr = Expression.Constant(entityMapper.TableName);
                var bodyExpr = Expression.Block(blockParameters, Expression.Invoke(ruleExpr, [origNameExpr, fieldValuesExpr]));
                return Expression.Lambda<Func<object, IDictionary<string, object>, object[], string>>(
                    bodyExpr, parameterExpr, shardingValuesExpr, fieldValuesExpr).Compile();
            });
            result = parameter => tableNameGetter.Invoke(parameter, shardingValues, fieldValues);
        }
        return result;
    }
    public static List<MemberInfo> GetMembers(Type entityType)
    {
        return typeMemberInfos.GetOrAdd(entityType, f => entityType.GetMembers(BindingFlags.Public | BindingFlags.Instance)
            .Where(f => f.MemberType == MemberTypes.Property || f.MemberType == MemberTypes.Field).ToList());
    }
    public static object CreateInstance(Type targetType)
    {
        if (targetType.IsValueType)
            return Activator.CreateInstance(targetType);
        var creator = creatorCache.GetOrAdd(targetType, f =>
        {
            var constructor = f.GetConstructor(Type.EmptyTypes);
            return Expression.Lambda<Func<object>>(Expression.New(constructor)).Compile();
        });
        return creator.Invoke();
    }
    public static object CreateInstance(Type targetType, Type[] parameterTypes, params object[] parameters)
    {
        var cacheKey = GetCacheKey(targetType, parameterTypes);
        var creator = parameterizedCreatorCache.GetOrAdd(cacheKey, f =>
        {
            var parametersExprs = Expression.Parameter(typeof(object[]), "parameters");
            var constructor = targetType.GetConstructor(parameterTypes);
            var argsExprs = new List<Expression>();
            for (int i = 0; i < parameterTypes.Length; i++)
            {
                var type = parameterTypes[i];
                if (type == typeof(object))
                    argsExprs.Add(Expression.ArrayIndex(parametersExprs, Expression.Constant(i)));
                else
                {
                    var paramExpr = Expression.ArrayIndex(parametersExprs, Expression.Constant(i));
                    argsExprs.Add(Expression.Convert(paramExpr, type));
                }
            }
            Expression bodyExpr = Expression.New(constructor, argsExprs);
            if (targetType != typeof(object))
                bodyExpr = Expression.Convert(bodyExpr, typeof(object));
            return Expression.Lambda<Func<object[], object>>(bodyExpr, parametersExprs).Compile();
        });
        return creator.Invoke(parameters);
    }
    public static object ReadList(Type targetType, Type entityType, ITheaDataReader reader, DbContext dbContext)
    {
        var cacheKey = HashCode.Combine(targetType, entityType, dbContext.OrmProvider.OrmProviderType);
        var typedReaderDeserializer = readerDeserializerGetters.GetOrAdd(cacheKey, f =>
        {
            //TODO: 根据映射获取ReaderFields列表，两个场景，1. targetType=entityType，2. targetType!=entityType           
            var readerExpr = Expression.Parameter(typeof(ITheaDataReader), "reader");
            var dbContextExpr = Expression.Parameter(typeof(DbContext), "dbContext");
            var blockBodies = new List<Expression>();
            var methodInfo = typeof(RepositoryHelper).GetMethod(nameof(ReadTypedList));
            methodInfo = methodInfo.MakeGenericMethod(targetType);
            var resultType = typeof(List<>).MakeGenericType(targetType);
            var resultLabelExpr = Expression.Label(resultType);
            blockBodies.Add(Expression.Return(resultLabelExpr, Expression.Call(methodInfo, readerExpr, dbContextExpr)));
            blockBodies.Add(Expression.Label(resultLabelExpr, Expression.Default(resultType)));
            var delegateType = typeof(Func<,,>).MakeGenericType(typeof(ITheaDataReader), typeof(DbContext), resultType);
            return Expression.Lambda(delegateType, Expression.Block(blockBodies), readerExpr, dbContextExpr).Compile();
        });
        return typedReaderDeserializer.DynamicInvoke(reader, dbContext);
    }
    public static Task<object> ReadListAsync(Type targetType, Type entityType, ITheaDataReader reader, DbContext dbContext, CancellationToken cancellationToken)
    {
        var cacheKey = HashCode.Combine(targetType, entityType, dbContext.OrmProvider.OrmProviderType);
        var typedReaderDeserializer = readerDeserializerAsyncGetters.GetOrAdd(cacheKey, f =>
        {
            var readerExpr = Expression.Parameter(typeof(ITheaDataReader), "reader");
            var dbContextExpr = Expression.Parameter(typeof(DbContext), "dbContext");
            var cancellationTokenExpr = Expression.Parameter(typeof(CancellationToken), "cancellationToken");
            var blockBodies = new List<Expression>();
            var methodInfo = typeof(RepositoryHelper).GetMethod(nameof(ReadTypedListAsync));
            methodInfo = methodInfo.MakeGenericMethod(entityType);
            var listType = typeof(List<>).MakeGenericType(entityType);
            var targetType = typeof(Task<>).MakeGenericType(listType);
            var resultLabelExpr = Expression.Label(targetType);
            blockBodies.Add(Expression.Return(resultLabelExpr, Expression.Call(methodInfo, readerExpr, dbContextExpr, cancellationTokenExpr)));
            blockBodies.Add(Expression.Label(resultLabelExpr, Expression.Default(targetType)));
            var delegateType = typeof(Func<,,,>).MakeGenericType(typeof(ITheaDataReader), typeof(DbContext), typeof(CancellationToken), targetType);
            return Expression.Lambda(delegateType, Expression.Block(blockBodies), readerExpr, dbContextExpr, cancellationTokenExpr).Compile();
        });
        return (Task<object>)typedReaderDeserializer.DynamicInvoke(reader, dbContext, cancellationToken);
    }
    public static List<TTarget> ReadTypedList<TTarget>(ITheaDataReader reader, DbContext dbContext)
    {
        var result = new List<TTarget>();
        var entityType = typeof(TTarget);
        var deserializer = reader.GetReaderDeserializer(entityType, dbContext);
        while (reader.Read())
            result.Add((TTarget)deserializer.Invoke(reader));
        return result;
    }
    public static async Task<List<TEntity>> ReadTypedListAsync<TEntity>(ITheaDataReader reader, DbContext dbContext, CancellationToken cancellationToken)
    {
        var result = new List<TEntity>();
        var entityType = typeof(TEntity);
        var deserializer = reader.GetReaderDeserializer(entityType, dbContext);
        while (await reader.ReadAsync(cancellationToken))
            result.Add((TEntity)deserializer.Invoke(reader));
        return result;
    }
    public static Func<object, object[], object> GetMemberValueGetter(MemberInfo memberInfo)
    {
        var entityType = memberInfo.DeclaringType;
        var cacheKey = HashCode.Combine(entityType, memberInfo);
        return memberGetterCache.GetOrAdd(cacheKey, f =>
        {
            Expression valueExpr;
            var targetExpr = Expression.Parameter(typeof(object), "target");
            var parametersExpr = Expression.Parameter(typeof(object[]), "parameters");
            if (memberInfo is FieldInfo fieldInfo)
            {
                if (fieldInfo.IsStatic) valueExpr = Expression.Field(null, fieldInfo);
                else
                {
                    var typedObjExpr = Expression.Convert(targetExpr, entityType);
                    valueExpr = Expression.Field(typedObjExpr, fieldInfo);
                }
            }
            else if (memberInfo is PropertyInfo propertyInfo)
            {
                var indexParameters = propertyInfo.GetIndexParameters();
                var isIndex = indexParameters != null && indexParameters.Length > 0;
                var methodInfo = propertyInfo.GetGetMethod();
                if (methodInfo.IsStatic) valueExpr = Expression.Call(methodInfo);
                else
                {
                    var typedTargetExpr = Expression.Convert(targetExpr, entityType);
                    if (isIndex) valueExpr = Expression.Call(typedTargetExpr, methodInfo, parametersExpr);
                    else valueExpr = Expression.Call(typedTargetExpr, methodInfo);
                }
            }
            else throw new NotSupportedException("不支持的成员访问");

            if (valueExpr.Type != typeof(object))
                valueExpr = Expression.Convert(valueExpr, typeof(object));
            return Expression.Lambda<Func<object, object[], object>>(valueExpr, targetExpr, parametersExpr).Compile();
        });
    }
    public static Action<object, object> GetMemberValueSetter(MemberInfo memberInfo)
    {
        var type = memberInfo.DeclaringType;
        var cacheKey = HashCode.Combine(type, memberInfo);
        return memberSetterCache.GetOrAdd(cacheKey, f =>
        {
            Expression bodyExpr = null;
            var objExpr = Expression.Parameter(typeof(object), "obj");
            var valueExpr = Expression.Parameter(typeof(object), "value");
            if (memberInfo is FieldInfo fieldInfo)
            {
                var typedValueExpr = Expression.Convert(valueExpr, fieldInfo.FieldType);
                if (fieldInfo.IsStatic)
                    bodyExpr = Expression.Assign(Expression.Field(null, fieldInfo), typedValueExpr);
                else
                {
                    var typedObjExpr = Expression.Convert(objExpr, type);
                    bodyExpr = Expression.Assign(Expression.Field(typedObjExpr, fieldInfo), typedValueExpr);
                }
            }
            else if (memberInfo is PropertyInfo propertyInfo)
            {
                var methodInfo = propertyInfo.GetSetMethod();
                var typedValueExpr = Expression.Convert(valueExpr, propertyInfo.PropertyType);
                if (methodInfo.IsStatic)
                    bodyExpr = Expression.Call(methodInfo, typedValueExpr);
                else
                {
                    var typedObjExpr = Expression.Convert(objExpr, type);
                    bodyExpr = Expression.Call(typedObjExpr, methodInfo, typedValueExpr);
                }
            }
            else throw new NotSupportedException("不支持的成员访问");
            return Expression.Lambda<Action<object, object>>(bodyExpr, objExpr, valueExpr).Compile();
        });
    }
    public static Func<ITheaDataReader, object> CreateReaderValueTupleDeserializer(Type targetType, DbContext dbContext, ITheaDataReader reader)
    {
        var readerExpr = Expression.Parameter(typeof(ITheaDataReader), "reader");
        var index = 0;
        var target = NewBuildInfo(targetType);
        var blockParameters = new List<ParameterExpression>();
        var blockBodies = new List<Expression>();
        while (index < reader.FieldCount)
        {
            //使用原始SQL才有可能SQL中的字段名与成员名不一致，或是没有加 AS成员名
            var fieldType = reader.GetFieldType(index);
            var memberInfo = targetType.GetMember($"Item{index + 1}")[0];
            var readerValueExpr = GetTypedReaderValue(dbContext, readerExpr, Expression.Constant(index),
                memberInfo.GetMemberType(), fieldType, null, false, blockParameters, blockBodies);
            target.Arguments.Add(readerValueExpr);
            index++;
        }
        var resultLabelExpr = Expression.Label(typeof(object));
        Expression returnExpr = Expression.New(target.Constructor, target.Arguments);
        returnExpr = Expression.Convert(returnExpr, typeof(object));

        blockBodies.Add(Expression.Return(resultLabelExpr, returnExpr));
        blockBodies.Add(Expression.Label(resultLabelExpr, Expression.Default(typeof(object))));
        return Expression.Lambda<Func<ITheaDataReader, object>>(Expression.Block(blockParameters, blockBodies), readerExpr).Compile();
    }
    public static Func<ITheaDataReader, object> CreateReaderEntityDeserializer(Type targetType, DbContext dbContext, ITheaDataReader reader)
    {
        var readerExpr = Expression.Parameter(typeof(ITheaDataReader), "reader");
        var ormProviderExpr = Expression.Constant(dbContext.OrmProvider);
        var memberInfos = GetMembers(targetType).Where(f => f.CanWrite).ToList();
        var index = 0;
        var target = NewBuildInfo(targetType);
        var blockParameters = new List<ParameterExpression>();
        var blockBodies = new List<Expression>();

        while (index < reader.FieldCount)
        {
            var fieldName = reader.GetName(index);
            //使用原始SQL才有可能SQL中的字段名与成员名不一致，或是没有加 AS成员名
            if (!dbContext.EntityMapProvider.TryMapMember(targetType, fieldName, out MemberMap memberMapper))
                throw new Exception($"SQL中字段{fieldName}映射不到模型{targetType.FullName}任何栏位,或者没有添加AS子句");

            var fieldType = reader.GetFieldType(index);
            var readerValueExpr = GetTypedReaderValue(dbContext, readerExpr, Expression.Constant(index),
                memberMapper.MemberType, fieldType, memberMapper, false, blockParameters, blockBodies);

            if (!target.IsDefault) target.Arguments.Add(readerValueExpr);
            else if (memberMapper.Member.CanWrite)
                target.Bindings.Add(Expression.Bind(memberMapper.Member, readerValueExpr));
            index++;
        }
        var resultLabelExpr = Expression.Label(typeof(object));
        Expression returnExpr;
        if (target.IsDefault) returnExpr = Expression.MemberInit(Expression.New(target.Constructor), target.Bindings);
        else returnExpr = Expression.New(target.Constructor, target.Arguments);
        returnExpr = Expression.Convert(returnExpr, typeof(object));

        blockBodies.Add(Expression.Return(resultLabelExpr, returnExpr));
        blockBodies.Add(Expression.Label(resultLabelExpr, Expression.Default(typeof(object))));
        return Expression.Lambda<Func<ITheaDataReader, object>>(Expression.Block(blockParameters, blockBodies), readerExpr).Compile();
    }
    public static Func<ITheaDataReader, ReusableList<ReaderField>, object> CreateReaderDeferredValueDeserializer(DbContext dbContext, ITheaDataReader reader, ReusableList<ReaderField> readerFields)
    {
        var blockParameters = new List<ParameterExpression>();
        var blockBodies = new List<Expression>();
        var readerExpr = Expression.Parameter(typeof(ITheaDataReader), "reader");
        var readerFieldsExpr = Expression.Parameter(typeof(ReusableList<ReaderField>), "readerFields");

        Expression executeExpr = null;
        var readerField = readerFields[0];
        var newParameters = readerField.FieldParameters;
        var argsExprs = new List<Expression>();
        if (readerField.Fields != null && readerField.Fields.Count > 0)
        {
            var fieldType = reader.GetFieldType(0);
            var childReaderField = readerField.Fields[0];
            var readerValueExpr = GetTypedReaderValue(dbContext, readerExpr, Expression.Constant(0),
                childReaderField.ReaderType, fieldType, childReaderField.MemberMapper, false, blockParameters, blockBodies);
            argsExprs.Add(readerValueExpr);

            if (readerField.ValuesParameters.Count > 0)
            {
                newParameters.AddRange(readerField.ValuesParameters);
                var itemPropertyInfo = typeof(ReusableList<ReaderField>).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .Where(p => p.GetIndexParameters().Length == 1 && p.GetIndexParameters()[0].ParameterType == typeof(int)).First();
                var readerFieldExpr = Expression.Property(readerFieldsExpr, itemPropertyInfo, Expression.Constant(0));
                var localValuesExpr = Expression.Property(readerFieldExpr, nameof(ReaderField.LocalValues));
                itemPropertyInfo = typeof(List<object>).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .Where(p => p.GetIndexParameters().Length == 1 && p.GetIndexParameters()[0].ParameterType == typeof(int)).First();

                var localValueType = readerField.ValuesParameters[0].Type;
                Expression localValueExpr = Expression.Property(localValuesExpr, itemPropertyInfo, Expression.Constant(0));
                if (localValueType != typeof(object))
                    localValueExpr = Expression.Convert(localValueExpr, localValueType);
                argsExprs.Add(localValueExpr);
            }
        }
        if (newParameters.Count > 0)
            executeExpr = Expression.Invoke(Expression.Lambda(readerField.Expression, newParameters), argsExprs);
        else executeExpr = Expression.Invoke(Expression.Lambda(readerField.Expression));
        var resultLabelExpr = Expression.Label(typeof(object));
        var returnExpr = Expression.Convert(executeExpr, typeof(object));
        blockBodies.Add(Expression.Return(resultLabelExpr, returnExpr));
        blockBodies.Add(Expression.Label(resultLabelExpr, Expression.Default(typeof(object))));
        return Expression.Lambda<Func<ITheaDataReader, ReusableList<ReaderField>, object>>(Expression.Block(blockParameters,
            blockBodies), readerExpr, readerFieldsExpr).Compile();
    }
    public static Func<ITheaDataReader, ReusableList<ReaderField>, object> CreateReaderEntityDeserializer(Type targetType, DbContext dbContext, ITheaDataReader reader, ReusableList<ReaderField> readerFields)
    {
        var blockParameters = new List<ParameterExpression>();
        var blockBodies = new List<Expression>();
        var readerExpr = Expression.Parameter(typeof(ITheaDataReader), "reader");
        var readerFieldsExpr = Expression.Parameter(typeof(ReusableList<ReaderField>), "readerFields");
        var ormProviderExpr = Expression.Constant(dbContext.OrmProvider);

        //IDataReader的索引，readerFields的索引
        int index = 0, readerIndex = 0;
        var root = NewBuildInfo(targetType);
        var current = root;
        var parent = root;
        var readerBuilders = new Dictionary<string, EntityBuilder>();
        var deferredBuilders = new Stack<EntityBuilder>();
        var entityMapProvider = dbContext.EntityMapProvider;
        var includeFieldReaders = readerFields.FindAll(f => f.FieldType == ReaderFieldType.DeferredIncludeRef);
        if (includeFieldReaders != null && includeFieldReaders.Count > 0)
        {
            foreach (var readerField in includeFieldReaders)
            {
                if (!readerField.TargetMember.CanWrite)
                    throw new NotSupportedException($"类{targetType.FullName}的成员{readerField.TargetMember.Name}不是可写属性，引用Include Many字段[{readerField.Expression}]必须是可写属性才可赋值");
            }
        }
        foreach (var readerField in readerFields)
        {
            if (readerField.FieldType == ReaderFieldType.DeferredIncludeRef)
            {
                if (!current.IsDefault)
                {
                    var memberType = readerField.TargetMember.GetMemberType();
                    if (memberType.IsArray) throw new NotSupportedException("不支持匿名类型中数组类型属性");
                    if (memberType.IsInterface && memberType.IsGenericType)
                    {
                        var genericType = memberType.GetGenericArguments()[0];
                        memberType = typeof(List<>).MakeGenericType(genericType);
                    }
                    var constructor = memberType.GetConstructor(Type.EmptyTypes);
                    if (constructor == null) throw new NotSupportedException($"{memberType.FullName}类型不存在默认的构造方法");
                    current.Arguments.Add(Expression.New(constructor));
                }
                readerIndex++;
                continue;
            }
            switch (readerField.FieldType)
            {
                case ReaderFieldType.Field:
                    if (readerField.IsDeferredFields)
                    {
                        //支持延迟方法调用、属性访问，一切均可延迟，但必须最后调用Deferred()方法
                        ExpressionType[] entityNodeTypes = [ExpressionType.New, ExpressionType.MemberInit];
                        if (readerField.ReaderType.IsEntityType(out _)
                            && entityNodeTypes.Contains(readerField.Expression.NodeType))
                        {
                            current = NewBuildInfo(readerField.ReaderType, readerField.TargetMember, parent);
                            readerBuilders.TryAdd(readerField.Path, current);
                        }
                        //$"{f.OrderNo} : {f.TotalAmount.ToString("C")}"
                        //f.TotalAmount.ToString("C")
                        //"TotalAmount: " + (f.Price * f.Quantity).ToString("C")
                        //this.DeferredInvoke(f.Price, f.Quantity)
                        //new DateTimeOffset(DateTime.SpecifyKind(f.DateTimeField, DateTimeKind.Local)).UtcDateTime.Deferred()
                        //DateTimeOffset.FromUnixTimeMilliseconds(f.CreatedAt).UtcDateTime.Add(request.TimeZone.ToTimeZone()).Deferred()
                        Expression executeExpr = null;
                        var newParameters = readerField.FieldParameters;
                        var argsExprs = new List<Expression>();
                        if (readerField.Fields != null && readerField.Fields.Count > 0)
                        {
                            foreach (var childReaderField in readerField.Fields)
                            {
                                var fieldType = reader.GetFieldType(index);
                                var readerValueExpr = GetTypedReaderValue(dbContext, readerExpr, Expression.Constant(index),
                                    childReaderField.ReaderType, fieldType, readerField.MemberMapper, true, blockParameters, blockBodies);
                                argsExprs.Add(readerValueExpr);
                                index++;
                            }
                            if (readerField.ValuesParameters != null && readerField.ValuesParameters.Count > 0)
                            {
                                newParameters.AddRange(readerField.ValuesParameters);
                                var itemPropertyInfo = typeof(ReusableList<ReaderField>).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                                    .Where(p => p.GetIndexParameters().Length == 1 && p.GetIndexParameters()[0].ParameterType == typeof(int)).First();
                                var myReaderIndex = readerFields.IndexOf(readerField);
                                var readerFieldExpr = Expression.Property(readerFieldsExpr, itemPropertyInfo, Expression.Constant(myReaderIndex));
                                var localValuesExpr = Expression.Property(readerFieldExpr, nameof(ReaderField.LocalValues));
                                itemPropertyInfo = typeof(List<object>).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                                    .Where(p => p.GetIndexParameters().Length == 1 && p.GetIndexParameters()[0].ParameterType == typeof(int)).First();

                                for (int i = 0; i < readerField.ValuesParameters.Count; i++)
                                {
                                    var localValueType = readerField.ValuesParameters[i].Type;
                                    Expression localValueExpr = Expression.Property(localValuesExpr, itemPropertyInfo, Expression.Constant(i));
                                    if (localValueType != typeof(object))
                                        localValueExpr = Expression.Convert(localValueExpr, localValueType);
                                    argsExprs.Add(localValueExpr);
                                }
                            }
                        }
                        else index++;

                        if (newParameters.Count > 0)
                            executeExpr = Expression.Invoke(Expression.Lambda(readerField.Expression, newParameters), argsExprs);
                        else executeExpr = Expression.Invoke(Expression.Lambda(readerField.Expression));
                        //把延迟方法调用委托当作参数传进来，这样缓存才有效，相同key，不同的延迟方法
                        if (!current.IsDefault) current.Arguments.Add(executeExpr);
                        else if (readerField.TargetMember.CanWrite) current.Bindings.Add(Expression.Bind(readerField.TargetMember, executeExpr));
                    }
                    else
                    {
                        //单个字段和RawSql单个字段场景
                        var fieldType = reader.GetFieldType(index);
                        var readerValueExpr = GetTypedReaderValue(dbContext, readerExpr, Expression.Constant(index),
                            readerField.ReaderType, fieldType, readerField.MemberMapper, true, blockParameters, blockBodies);
                        if (!current.IsDefault) current.Arguments.Add(readerValueExpr);
                        else if (readerField.TargetMember.CanWrite) current.Bindings.Add(Expression.Bind(readerField.TargetMember, readerValueExpr));
                        index++;
                    }
                    break;
                case ReaderFieldType.Expression:
                    {
                        //单个字段和RawSql单个字段场景
                        var fieldType = reader.GetFieldType(index);
                        var readerValueExpr = GetTypedReaderValue(dbContext, readerExpr, Expression.Constant(index),
                            readerField.ReaderType, fieldType, readerField.MemberMapper, true, blockParameters, blockBodies);
                        if (!current.IsDefault) current.Arguments.Add(readerValueExpr);
                        else if (readerField.TargetMember.CanWrite) current.Bindings.Add(Expression.Bind(readerField.TargetMember, readerValueExpr));
                        index++;
                    }
                    break;
                case ReaderFieldType.RawSql:
                    var myTargetType = targetType;
                    var isEntityType = false;
                    if (readerField.IsTarget && readerField.FieldsCount == 0)
                        readerField.FieldsCount = reader.FieldCount;
                    if (readerField.ReaderType.IsEntityType(out _))
                    {
                        isEntityType = true;
                        if (!readerField.IsTarget)
                        {
                            current = NewBuildInfo(readerField.ReaderType, readerField.TargetMember, parent);
                            myTargetType = readerField.ReaderType;
                        }
                    }
                    var memberInfos = myTargetType.GetMembers(BindingFlags.Public | BindingFlags.Instance)
                        .Where(f => f.CanWrite).ToList();
                    for (int i = 0; i < readerField.FieldsCount; i++)
                    {
                        var fieldName = reader.GetName(index);
                        //手写sql，有时没有写AS，或是写错了，导致字段名与成员名不一致，所以需要尝试映射一下
                        //支持忽略大小写、去除多余下划线的映射，增加映射成功率
                        var memberType = readerField.ReaderType;
                        var memberInfo = readerField.TargetMember;
                        if (readerField.FieldsCount > 1)
                        {
                            if (!entityMapProvider.TryMapMember(fieldName, memberInfos, out var myMemberInfo))
                            {
                                index++;
                                continue;
                            }
                            memberInfo = myMemberInfo;
                            memberType = memberInfo.GetMemberType();
                        }
                        var fieldType = reader.GetFieldType(index);
                        var readerValueExpr = GetTypedReaderValue(dbContext, readerExpr, Expression.Constant(index),
                            memberType, fieldType, null, true, blockParameters, blockBodies);
                        if (!current.IsDefault) current.Arguments.Add(readerValueExpr);
                        else if (memberInfo.CanWrite) current.Bindings.Add(Expression.Bind(memberInfo, readerValueExpr));
                        index++;
                    }
                    if (isEntityType && !readerField.IsTarget)
                    {
                        Expression instanceExpr = null;
                        if (current.IsDefault)
                            instanceExpr = Expression.MemberInit(Expression.New(current.Constructor), current.Bindings);
                        else instanceExpr = Expression.New(current.Constructor, current.Arguments);
                        current.InstanceExpr = instanceExpr;
                        if (!current.Parent.IsDefault) current.Parent.Arguments.Add(instanceExpr);
                        else if (current.FromMember.CanWrite) current.Parent.Bindings.Add(Expression.Bind(current.FromMember, instanceExpr));
                    }
                    break;
                default:
                    //实体类型、引用实体类型的导航属性场景                    
                    if (readerField.FieldType == ReaderFieldType.IncludeRef)
                    {
                        //Include导航属性引用不能单独Select，前面一定有Parameter访问,readerFields已经存在了
                        var instanceExpr = readerBuilders[readerField.Path].InstanceExpr;
                        //此处生成的副本，从新new的一个对象
                        if (!parent.IsDefault) parent.Arguments.Add(instanceExpr);
                        else if (readerField.TargetMember.CanWrite) parent.Bindings.Add(Expression.Bind(readerField.TargetMember, instanceExpr));
                    }
                    else
                    {
                        //默认是目标类型，并且也只有第一个ReaderField才是目标类型
                        if (!readerField.IsTarget && readerField.ReaderType.IsEntityType(out _))
                        {
                            if (readerField.Parent != null)
                                parent = readerBuilders[readerField.Parent.Path];
                            else parent = root;
                            current = NewBuildInfo(readerField.ReaderType, readerField.TargetMember, parent);
                        }

                        //不是主表，只要有一个主键字段值为null，就说明这条数据不存在
                        if (!readerField.IsGroupingField && !readerField.IsMaster)
                        {
                            var requiredField = readerField.Fields.Find(f => f.MemberMapper.IsKey || f.MemberMapper.IsRequired);
                            if (requiredField == null)
                                throw new NotSupportedException($"表{readerField.TableSegment.Mapper.TableName}至少包含一个非空字段");
                            current.RequiredIndex = index + readerField.Fields.IndexOf(requiredField);
                            var typedLocalExpr = Expression.Variable(readerField.ReaderType, $"local{blockParameters.Count}");
                            blockParameters.Add(typedLocalExpr);
                            current.InstanceExpr = typedLocalExpr;
                            current.IsNullable = true;
                        }

                        for (int i = 0; i < readerField.Fields.Count; i++)
                        {
                            var fieldType = reader.GetFieldType(index);
                            var myReaderField = readerField.Fields[i];
                            var readerValueExpr = GetTypedReaderValue(dbContext, readerExpr, Expression.Constant(index),
                                myReaderField.ReaderType, fieldType, myReaderField.MemberMapper, true, blockParameters, blockBodies);

                            if (!current.IsDefault) current.Arguments.Add(readerValueExpr);
                            else if (myReaderField.TargetMember.CanWrite) current.Bindings.Add(Expression.Bind(myReaderField.TargetMember, readerValueExpr));
                            index++;
                        }

                        //有include对象
                        if (readerField.HasNextInclude)
                        {
                            deferredBuilders.Push(current);
                            readerBuilders.TryAdd(readerField.Path, current);
                        }
                        else if (current.Parent != null)
                        {
                            EntityBuilder nextBuilder = null;
                            do
                            {
                                //创建子对象，并赋值给父对象的属性,直到Select语句
                                if (nextBuilder != null)
                                    current = nextBuilder;
                                if (current.Parent == null) break;

                                Expression instanceExpr = null;
                                if (current.IsDefault)
                                    instanceExpr = Expression.MemberInit(Expression.New(current.Constructor), current.Bindings);
                                else instanceExpr = Expression.New(current.Constructor, current.Arguments);

                                if (current.IsNullable)
                                {
                                    //只要有一个非空字段值为null，就说明这条数据不存在
                                    var typedLocalExpr = current.InstanceExpr;
                                    var methodInfo = typeof(IDataRecord).GetMethod(nameof(IDataRecord.IsDBNull));
                                    var indexExpr = Expression.Constant(current.RequiredIndex);
                                    var isDbNullExpr = Expression.Call(readerExpr, methodInfo, indexExpr);
                                    var setNullExpr = Expression.Assign(typedLocalExpr, Expression.Constant(null, current.TargetType));
                                    var setValueExpr = Expression.Assign(typedLocalExpr, instanceExpr);
                                    blockBodies.Add(Expression.IfThenElse(isDbNullExpr, setNullExpr, setValueExpr));
                                    instanceExpr = typedLocalExpr;
                                }
                                else current.InstanceExpr = instanceExpr;

                                if (current.Parent == null) break;
                                if (!current.Parent.IsDefault) current.Parent.Arguments.Add(instanceExpr);
                                else if (current.FromMember.CanWrite) current.Parent.Bindings.Add(Expression.Bind(current.FromMember, instanceExpr));
                            }
                            while (deferredBuilders.TryPop(out nextBuilder));
                            current = current.Parent;
                        }
                    }
                    break;
            }
            readerIndex++;
        }
        var resultLabelExpr = Expression.Label(typeof(object));
        Expression returnExpr = null;
        if (root.IsDefault)
            returnExpr = Expression.MemberInit(Expression.New(root.Constructor), root.Bindings);
        else returnExpr = Expression.New(root.Constructor, root.Arguments);
        returnExpr = Expression.Convert(returnExpr, typeof(object));

        blockBodies.Add(Expression.Return(resultLabelExpr, returnExpr));
        blockBodies.Add(Expression.Label(resultLabelExpr, Expression.Default(typeof(object))));
        return Expression.Lambda<Func<ITheaDataReader, ReusableList<ReaderField>, object>>(Expression.Block(blockParameters,
            blockBodies), readerExpr, readerFieldsExpr).Compile();
    }
    private static Expression SetMemberValue(EntityBuilder current)
    {
        Expression setValueExpr = null;
        var fromMember = current.FromMember;
        var parentExpr = current.Parent.InstanceExpr;
        var valueExpr = current.InstanceExpr;
        if (fromMember is FieldInfo fieldInfo)
        {
            if (fieldInfo.IsStatic)
                setValueExpr = Expression.Assign(Expression.Field(null, fieldInfo), valueExpr);
            else setValueExpr = Expression.Assign(Expression.Field(parentExpr, fieldInfo), valueExpr);
        }
        else if (fromMember is PropertyInfo propertyInfo)
        {
            var methodInfo = propertyInfo.GetSetMethod();
            if (methodInfo.IsStatic)
                setValueExpr = Expression.Call(methodInfo, valueExpr);
            else setValueExpr = Expression.Call(parentExpr, methodInfo, valueExpr);
        }
        return setValueExpr;
    }
    private static Expression ReadEntityValues(DbContext dbContext, ITheaDataReader reader, ReaderField readerField, ref int index,
        Type targetType, ParameterExpression readerExpr, EntityBuilder current, List<ParameterExpression> blockParameters, List<Expression> blockBodies)
    {
        int keyIndex = 0;
        var myBlockParameters = blockParameters;
        var myBlockBodies = blockBodies;
        var isNullable = !readerField.IsGroupingField && !readerField.IsMaster;
        //不是主表，只要有一个主键字段值为null，就说明这条数据不存在
        if (isNullable)
        {
            var isRequiredField = readerField.Fields.Find(f => f.MemberMapper.IsKey || f.MemberMapper.IsRequired);
            if (isRequiredField == null)
                throw new NotSupportedException($"表{readerField.TableSegment.Mapper.TableName}至少包含一个非空字段");
            keyIndex = index + readerField.Fields.IndexOf(isRequiredField);
            myBlockParameters = new List<ParameterExpression>();
            myBlockBodies = new List<Expression>();
        }
        for (int i = 0; i < readerField.Fields.Count; i++)
        {
            var fieldType = reader.GetFieldType(index);
            var myReaderField = readerField.Fields[i];
            var readerValueExpr = GetTypedReaderValue(dbContext, readerExpr, Expression.Constant(index),
                myReaderField.ReaderType, fieldType, myReaderField.MemberMapper, false, myBlockParameters, myBlockBodies);

            if (!current.IsDefault) current.Arguments.Add(readerValueExpr);
            else if (myReaderField.TargetMember.CanWrite) current.Bindings.Add(Expression.Bind(myReaderField.TargetMember, readerValueExpr));
            index++;
        }
        Expression instanceExpr = null;
        if (!readerField.IsTarget || readerField.HasNextInclude)
        {
            if (current.IsDefault)
                instanceExpr = Expression.MemberInit(Expression.New(current.Constructor), current.Bindings);
            else instanceExpr = Expression.New(current.Constructor, current.Arguments);
            current.InstanceExpr = instanceExpr;
        }
        if (readerField.IsTarget)
            return instanceExpr;

        if (isNullable)
        {
            var typedLocalExpr = Expression.Variable(targetType, $"local{blockParameters.Count}");
            blockParameters.Add(typedLocalExpr);
            blockBodies.Add(Expression.Assign(typedLocalExpr, instanceExpr));
            instanceExpr = typedLocalExpr;
            current.InstanceExpr = typedLocalExpr;

            //只要有一个非空字段值为null，就说明这条数据不存在
            var methodInfo = typeof(IDataRecord).GetMethod(nameof(IDataRecord.IsDBNull));
            var indexExpr = Expression.Constant(keyIndex);
            var isDbNullExpr = Expression.Call(readerExpr, methodInfo, indexExpr);
            var setNullExpr = Expression.Assign(typedLocalExpr, Expression.Constant(null, targetType));
            var setTypedValueExpr = Expression.Block(myBlockParameters, myBlockBodies);
            blockBodies.Add(Expression.IfThenElse(isDbNullExpr, setNullExpr, setTypedValueExpr));
        }
        return instanceExpr;
    }
    public static Expression GetTypedReaderValue(DbContext dbContext, ParameterExpression readerExpr, Expression indexExpr,
        Type targetType, Type fieldType, MemberMap memberMapper, bool isNullable, List<ParameterExpression> blockParameters, List<Expression> blockBodies)
    {
        var methodInfo = typeof(IDataRecord).GetMethod(nameof(IDataRecord.GetValue), [typeof(int)]);
        var typedLocalExpr = Expression.Variable(targetType, $"local{blockParameters.Count}");
        blockParameters.Add(typedLocalExpr);
        var readerValueExpr = Expression.Call(readerExpr, methodInfo, indexExpr);
        Expression targetValueExpr = null;
        if (memberMapper != null)
        {
            if (memberMapper.TypeHandler != null)
            {
                methodInfo = typeof(ITypeHandler).GetMethod(nameof(ITypeHandler.Parse));
                var typeHandlerExpr = Expression.Constant(memberMapper.TypeHandler);
                var targetTypeExpr = Expression.Constant(targetType);
                targetValueExpr = Expression.Call(typeHandlerExpr, methodInfo, targetTypeExpr, readerValueExpr);
                targetValueExpr = Expression.Convert(targetValueExpr, targetType);
            }
            else targetValueExpr = GetReaderValue(targetType, fieldType, dbContext, readerValueExpr, isNullable || !memberMapper.IsRequired, true);
        }
        else targetValueExpr = GetReaderValue(targetType, fieldType, dbContext, readerValueExpr, true, true);
        blockBodies.Add(Expression.Assign(typedLocalExpr, targetValueExpr));
        return typedLocalExpr;
    }
    public static Expression GetReaderValue(Type targetType, Type fieldType, DbContext dbContext, Expression readerValueExpr, bool isNullableField, bool isTypedValue)
    {
        Expression targetValueExpr = readerValueExpr;
        var underlyingType = Nullable.GetUnderlyingType(targetType);
        var isNullableType = underlyingType != null;
        underlyingType ??= targetType;
        if (underlyingType != fieldType)
        {
            var valueGetter = dbContext.OrmProvider.GetReaderValueGetter(underlyingType, fieldType, dbContext.Options);
            targetValueExpr = Expression.Invoke(Expression.Constant(valueGetter), readerValueExpr);
        }
        if (!isNullableType && !isNullableField)
        {
            if (isTypedValue) targetValueExpr = Expression.Convert(targetValueExpr, targetType);
            return targetValueExpr;
        }

        var resultType = isTypedValue ? targetType : typeof(object);
        if (isNullableField)
        {
            Expression defaultExpr;
            var isDbNullExpr = Expression.Equal(readerValueExpr, Expression.Constant(DBNull.Value));
            if (isNullableType)
            {
                defaultExpr = Expression.Constant(null, resultType);
                targetValueExpr = Expression.Convert(targetValueExpr, underlyingType);
                targetValueExpr = Expression.Convert(targetValueExpr, targetType);
                if (!isTypedValue) targetValueExpr = Expression.Convert(targetValueExpr, resultType);
            }
            else
            {
                defaultExpr = Expression.Default(resultType);
                targetValueExpr = Expression.Convert(targetValueExpr, targetType);
                if (!isTypedValue) targetValueExpr = Expression.Convert(targetValueExpr, resultType);
            }
            targetValueExpr = Expression.Condition(isDbNullExpr, defaultExpr, targetValueExpr);
        }
        return targetValueExpr;
    }
    public static Delegate GetReaderValueDeserializer(Type targetType, Type fieldType, DbContext dbContext, bool isNullableField, bool isTypedValue)
    {
        var cacheKey = HashCode.Combine(targetType, fieldType, isNullableField, isTypedValue);
        var typedReaderValueDeserializerCache = readerValueDeserializerCache.GetOrAdd(targetType, f => new());
        return typedReaderValueDeserializerCache.GetOrAdd(cacheKey, f =>
        {
            var readerExpr = Expression.Parameter(typeof(ITheaDataReader), "reader");
            var indexExpr = Expression.Parameter(typeof(int), "index");
            var methodInfo = typeof(IDataRecord).GetMethod("GetValue");
            var readerValueExpr = Expression.Call(readerExpr, methodInfo, indexExpr);
            var targetValueExpr = GetReaderValue(targetType, fieldType, dbContext, readerValueExpr, isNullableField, isTypedValue);
            return Expression.Lambda(targetValueExpr, readerExpr, indexExpr).Compile();
        });
    }

    private static EntityBuilder NewBuildInfo(Type targetType, MemberInfo fromMember = null, EntityBuilder parent = null)
    {
        bool isDefaultCtor = false;
        List<MemberBinding> bindings = null;
        List<Expression> ctorArguments = null;

        var ctor = targetType.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
        if (ctor != null)
        {
            bindings = new List<MemberBinding>();
            isDefaultCtor = true;
        }
        else
        {
            ctor = targetType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(f => f.IsPublic ? 0 : (f.IsPrivate ? 2 : 1)).First();
            ctorArguments = new List<Expression>();
        }
        return new EntityBuilder
        {
            TargetType = targetType,
            IsDefault = isDefaultCtor,
            Constructor = ctor,
            Bindings = bindings,
            Arguments = ctorArguments,
            FromMember = fromMember,
            Parent = parent
        };
    }
    private static int GetCacheKey(Type targetType, Type[] parameterTypes)
    {
        var hashCode = new HashCode();
        hashCode.Add(targetType);
        foreach (var type in parameterTypes)
            hashCode.Add(type);
        return hashCode.ToHashCode();
    }
    class EntityBuilder
    {
        public Type TargetType { get; set; }
        public bool IsDefault { get; set; }
        public ConstructorInfo Constructor { get; set; }
        public List<MemberBinding> Bindings { get; set; }
        public List<Expression> Arguments { get; set; }
        public MemberInfo FromMember { get; set; }
        public EntityBuilder Parent { get; set; }
        public Expression InstanceExpr { get; set; }
        public bool IsNullable { get; set; }
        public int RequiredIndex { get; set; }
    }
}