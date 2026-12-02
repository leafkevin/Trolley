using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Linq.Expressions;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Trolley;

public class Create : DialectProvider, ICreate
{
    #region Properties
    public ICreateVisitor Visitor { get; protected set; }
    #endregion

    #region Constructor
    public Create(Type entityType, DbContext dbContext)
    {
        this.DbContext = dbContext;
        var command = this.CreateMasterCommand();
        this.Visitor = this.DbContext.OrmProvider.NewCreateVisitor(entityType, dbContext, 'a', command);
    }
    #endregion

    #region Sharding
    public virtual ICreate UseTable(string tableName)
    {
        this.Visitor.UseTable(this.Visitor.Tables[0], tableName);
        return this;
    }
    public virtual ICreate UseTableBy(params object[] fieldValues)
    {
        this.Visitor.UseTableBy(TableUsageMode.WriteOnly, this.Visitor.Tables[0], fieldValues);
        return this;
    }
    public virtual ICreate UseTable(Func<object, string> tableNameGetter)
    {
        this.Visitor.UseTable(this.Visitor.Tables[0], tableNameGetter);
        return this;
    }
    #endregion

    #region UseTableSchema
    public virtual ICreate UseTableSchema(string tableSchema)
    {
        this.Visitor.UseTableSchema(this.Visitor.Tables[0], tableSchema);
        return this;
    }
    #endregion

    #region WithTableTrailing
    public virtual ICreate WithTableTrailing(string rawSql)
    {
        this.Visitor.WithTableTrailing(this.Visitor.Tables[0], rawSql);
        return this;
    }
    #endregion

    #region WithBy
    public virtual IContinuedCreate WithBy(object insertObj)
    {
        if (insertObj == null)
            throw new ArgumentNullException(nameof(insertObj));
        if (insertObj is IEnumerable && insertObj is not string && insertObj is not IDictionary<string, object>)
            throw new NotSupportedException("只能插入单个实体，批量插入请使用WithBulkBy方法");
        var insertObjType = insertObj.GetType();
        if (!insertObjType.IsEntityType(out _))
            throw new NotSupportedException($"方法WithBy只支持类对象参数，不支持基础类型参数, insertObj类型: {insertObjType.FullName}");

        this.Visitor.WithBy(insertObj);
        return this.ormProvider.NewContinuedCreate(this.DbContext, this.Visitor);
    }
    #endregion

    #region WithBulk
    public virtual IBulkContinuedCreate WithBulk(IEnumerable insertObjs, int bulkCount = 500)
    {
        if (insertObjs == null)
            throw new ArgumentNullException(nameof(insertObjs));

        if (insertObjs is string || insertObjs is IDictionary<string, object>)
            throw new NotSupportedException("批量插入，单个对象类型只支持命名对象、匿名对象或是字典对象");
        bool isEmpty = true;
        foreach (var insertObj in insertObjs)
        {
            isEmpty = false;
            break;
        }
        if (isEmpty) throw new Exception("批量插入，insertObjs参数至少要有一条数据");

        this.Visitor.WithBulk(insertObjs, bulkCount);
        return this.ormProvider.NewBulkContinuedCreate(this.DbContext, this.Visitor);
    }
    #endregion
}
public class BulkCreated : DialectProvider, IBulkCreated
{
    #region Properties
    public ICreateVisitor Visitor { get; protected set; }
    #endregion

    #region Constructor
    public BulkCreated(DbContext dbContext, ICreateVisitor visitor)
    {
        this.DbContext = dbContext;
        this.Visitor = visitor;
    }
    #endregion

    #region WithRawSql
    public new IBulkCreated WithLeadingSql(string rawSql)
    {
        base.WithLeadingSql(rawSql);
        return this;
    }
    public new IBulkCreated WithTrailingSql(string rawSql)
    {
        base.WithTrailingSql(rawSql);
        return this;
    }
    #endregion

    #region Execute
    public virtual int Execute()
    {
        int result = 0;
        (var isNeedClose, var connection, var command) = this.UseMasterCommand(this.Visitor.Command);
        switch (this.Visitor.ActionMode)
        {
            case ActionMode.Bulk:
                (var shardingType, var shardingTables, var insertObjs, var bulkCount, var firstSqlSetter,
                    var loopSqlSetter, _, var readerFields) = this.Visitor.BuildWithBulk(command);

                int index = 0;
                var builder = new StringBuilder();
                void TabledExecute(string tableName, IEnumerable insertObjs)
                {
                    foreach (var insertObj in insertObjs)
                    {
                        loopSqlSetter.Invoke(command.Parameters, builder, this.DbContext, insertObj, index.ToString());
                        index++;
                        if (index >= bulkCount)
                        {
                            builder.Remove(builder.Length - 1, 1);
                            this.Initialize(command, builder.ToString());

                            result += command.ExecuteNonQuery();
                            builder.Clear();
                            command.Parameters.Clear();
                            firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                            index = 0;
                        }
                    }
                }
                connection.Open();
                if (shardingType == ShardingTableType.SplitTables)
                {
                    var tabledInsertObjs = shardingTables as Dictionary<string, List<object>>;
                    foreach (var tableName in tabledInsertObjs.Keys)
                    {
                        firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                        var tableParameters = tabledInsertObjs[tableName];
                        TabledExecute(tableName, tableParameters);
                    }
                }
                else
                {
                    var tableName = shardingTables as string;
                    firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                    TabledExecute(tableName, insertObjs);
                }
                if (index > 0)
                {
                    builder.Remove(builder.Length - 1, 1);
                    this.Initialize(command, builder.ToString());
                    result += command.ExecuteNonQuery();
                }
                builder.Clear();
                break;
            default:
                this.Initialize(command, this.Visitor.BuildSql(out _));
                connection.Open();
                result = command.ExecuteNonQuery();
                break;
        }

        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    public virtual async Task<int> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        int result = 0;
        (var isNeedClose, var connection, var command) = this.UseMasterCommand(this.Visitor.Command);
        switch (this.Visitor.ActionMode)
        {
            case ActionMode.Bulk:
                (var shardingType, var shardingTables, var insertObjs, var bulkCount, var firstSqlSetter,
                    var loopSqlSetter, var tailSql, var readerFields) = this.Visitor.BuildWithBulk(command);

                int index = 0;
                var builder = new StringBuilder();
                async Task TabledExecute(string tableName, IEnumerable insertObjs, CancellationToken cancellationToken)
                {
                    foreach (var insertObj in insertObjs)
                    {
                        loopSqlSetter.Invoke(command.Parameters, builder, this.DbContext, insertObj, index.ToString());
                        index++;
                        if (index >= bulkCount)
                        {
                            builder.Remove(builder.Length - 1, 1);
                            this.Initialize(command, builder.ToString());

                            result += await command.ExecuteNonQueryAsync(cancellationToken);
                            builder.Clear();
                            command.Parameters.Clear();
                            firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                            index = 0;
                        }
                    }
                }
                await connection.OpenAsync(cancellationToken);
                if (shardingType == ShardingTableType.SplitTables)
                {
                    var tabledInsertObjs = shardingTables as Dictionary<string, List<object>>;
                    foreach (var tableName in tabledInsertObjs.Keys)
                    {
                        firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                        var tableParameters = tabledInsertObjs[tableName];
                        await TabledExecute(tableName, tableParameters, cancellationToken);
                    }
                }
                else
                {
                    var tableName = shardingTables as string;
                    firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                    await TabledExecute(tableName, insertObjs, cancellationToken);
                }
                if (index > 0)
                {
                    builder.Remove(builder.Length - 1, 1);
                    this.Initialize(command, builder.ToString());
                    result += await command.ExecuteNonQueryAsync(cancellationToken);
                }
                builder.Clear();
                break;
            default:
                this.Initialize(command, this.Visitor.BuildSql(out _));
                await connection.OpenAsync(cancellationToken);
                result = await command.ExecuteNonQueryAsync(cancellationToken);
                break;
        }

        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    #endregion    

    #region ToSql
    public virtual string ToSql(out List<IDbDataParameter> dbParameters)
    {
        var sql = this.BuildSql(this.Visitor, out dbParameters, out _);
        this.Visitor.Dispose();
        this.Visitor = null;
        return sql;
    }
    #endregion
}
public class Created : BulkCreated, ICreated
{
    #region Constructor
    public Created(DbContext dbContext, ICreateVisitor visitor)
        : base(dbContext, visitor) { }
    #endregion

    #region WithRawSql
    public new ICreated WithLeadingSql(string rawSql)
    {
        base.WithLeadingSql(rawSql);
        return this;
    }
    public new ICreated WithTrailingSql(string rawSql)
    {
        base.WithTrailingSql(rawSql);
        return this;
    }
    #endregion

    #region Execute
    public virtual int Execute()
    {
        int result = 0;
        (var isNeedClose, var connection, var command) = this.UseMasterCommand(this.Visitor.Command);
        switch (this.Visitor.ActionMode)
        {
            case ActionMode.Bulk:
                (var shardingType, var shardingTables, var insertObjs, var bulkCount, var firstSqlSetter,
                    var loopSqlSetter, _, var readerFields) = this.Visitor.BuildWithBulk(command);

                int index = 0;
                var builder = new StringBuilder();
                void TabledExecute(string tableName, IEnumerable insertObjs)
                {
                    foreach (var insertObj in insertObjs)
                    {
                        loopSqlSetter.Invoke(command.Parameters, builder, this.DbContext, insertObj, index.ToString());
                        index++;
                        if (index >= bulkCount)
                        {
                            builder.Remove(builder.Length - 1, 1);
                            this.Initialize(command, builder.ToString());

                            result += command.ExecuteNonQuery();
                            builder.Clear();
                            command.Parameters.Clear();
                            firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                            index = 0;
                        }
                    }
                }
                connection.Open();
                if (shardingType == ShardingTableType.SplitTables)
                {
                    var tabledInsertObjs = shardingTables as Dictionary<string, List<object>>;
                    foreach (var tableName in tabledInsertObjs.Keys)
                    {
                        firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                        var tableParameters = tabledInsertObjs[tableName];
                        TabledExecute(tableName, tableParameters);
                    }
                }
                else
                {
                    var tableName = shardingTables as string;
                    firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                    TabledExecute(tableName, insertObjs);
                }
                if (index > 0)
                {
                    builder.Remove(builder.Length - 1, 1);
                    this.Initialize(command, builder.ToString());
                    result += command.ExecuteNonQuery();
                }
                builder.Clear();
                break;
            default:
                this.Initialize(command, this.Visitor.BuildSql(out _));
                connection.Open();
                result = command.ExecuteNonQuery();
                break;
        }

        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    public virtual async Task<int> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        int result = 0;
        (var isNeedClose, var connection, var command) = this.UseMasterCommand(this.Visitor.Command);
        switch (this.Visitor.ActionMode)
        {
            case ActionMode.Bulk:
                (var shardingType, var shardingTables, var insertObjs, var bulkCount, var firstSqlSetter,
                    var loopSqlSetter, var tailSql, var readerFields) = this.Visitor.BuildWithBulk(command);

                int index = 0;
                var builder = new StringBuilder();
                async Task TabledExecute(string tableName, IEnumerable insertObjs, CancellationToken cancellationToken)
                {
                    foreach (var insertObj in insertObjs)
                    {
                        loopSqlSetter.Invoke(command.Parameters, builder, this.DbContext, insertObj, index.ToString());
                        index++;
                        if (index >= bulkCount)
                        {
                            builder.Remove(builder.Length - 1, 1);
                            this.Initialize(command, builder.ToString());

                            result += await command.ExecuteNonQueryAsync(cancellationToken);
                            builder.Clear();
                            command.Parameters.Clear();
                            firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                            index = 0;
                        }
                    }
                }
                await connection.OpenAsync(cancellationToken);
                if (shardingType == ShardingTableType.SplitTables)
                {
                    var tabledInsertObjs = shardingTables as Dictionary<string, List<object>>;
                    foreach (var tableName in tabledInsertObjs.Keys)
                    {
                        firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                        var tableParameters = tabledInsertObjs[tableName];
                        await TabledExecute(tableName, tableParameters, cancellationToken);
                    }
                }
                else
                {
                    var tableName = shardingTables as string;
                    firstSqlSetter.Invoke(command.Parameters, builder, tableName);
                    await TabledExecute(tableName, insertObjs, cancellationToken);
                }
                if (index > 0)
                {
                    builder.Remove(builder.Length - 1, 1);
                    this.Initialize(command, builder.ToString());
                    result += await command.ExecuteNonQueryAsync(cancellationToken);
                }
                builder.Clear();
                break;
            default:
                this.Initialize(command, this.Visitor.BuildSql(out _));
                await connection.OpenAsync(cancellationToken);
                result = await command.ExecuteNonQueryAsync(cancellationToken);
                break;
        }

        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    #endregion

    #region ExecuteIdentity
    public virtual int ExecuteIdentity()
    {
        this.Visitor.IsReturnIdentity = true;
        (var isNeedClose, var connection, var command, _) = this.CreateExecuteCommand(this.Visitor);
        var result = this.QueryScalar<int>(isNeedClose, connection, command);
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    public virtual async Task<int> ExecuteIdentityAsync(CancellationToken cancellationToken = default)
    {
        this.Visitor.IsReturnIdentity = true;
        (var isNeedClose, var connection, var command, _) = this.CreateExecuteCommand(this.Visitor);
        var result = await this.QueryScalarAsync<int>(isNeedClose, connection, command, cancellationToken);
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    public virtual long ExecuteIdentityLong()
    {
        this.Visitor.IsReturnIdentity = true;
        (var isNeedClose, var connection, var command, _) = this.CreateExecuteCommand(this.Visitor);
        var result = this.QueryScalar<long>(isNeedClose, connection, command);
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    public virtual async Task<long> ExecuteIdentityLongAsync(CancellationToken cancellationToken = default)
    {
        this.Visitor.IsReturnIdentity = true;
        (var isNeedClose, var connection, var command, _) = this.CreateExecuteCommand(this.Visitor);
        var result = await this.QueryScalarAsync<long>(isNeedClose, connection, command, cancellationToken);
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    #endregion

    #region ToSql
    public virtual string ToSql(out List<IDbDataParameter> dbParameters)
    {
        var sql = this.BuildSql(this.Visitor, out dbParameters, out _);
        this.Visitor.Dispose();
        this.Visitor = null;
        return sql;
    }
    #endregion
}
public class ContinuedCreate : Created, IContinuedCreate
{
    #region Constructor
    public ContinuedCreate(DbContext dbContext, ICreateVisitor visitor)
        : base(dbContext, visitor) { }
    #endregion

    #region WithBy   
    public virtual IContinuedCreate WithBy(string fieldName, object fieldValue)
    {
        if (string.IsNullOrEmpty(fieldName))
            throw new ArgumentNullException(nameof(fieldName));
        if (fieldValue == null)
            throw new ArgumentNullException(nameof(fieldValue));
        this.Visitor.WithByField(fieldName, fieldValue);
        return this;
    }
    public virtual IContinuedCreate WithBy(bool condition, string fieldName, object fieldValue)
    {
        if (!condition) return this;
        return this.WithBy(fieldName, fieldValue);
    }
    #endregion
}
public class BulkContinuedCreate : BulkCreated, IBulkContinuedCreate
{
    #region Constructor
    public BulkContinuedCreate(DbContext dbContext, ICreateVisitor visitor)
        : base(dbContext, visitor) { }
    #endregion

    #region WithBy
    public virtual IBulkContinuedCreate WithBy(object insertObj)
    {
        if (insertObj == null)
            throw new ArgumentNullException(nameof(insertObj));
        if (insertObj is IEnumerable && insertObj is not string && insertObj is not IDictionary<string, object>)
            throw new NotSupportedException("只能插入单个实体，批量插入请使用WithBulkBy方法");
        var insertObjType = insertObj.GetType();
        if (!insertObjType.IsEntityType(out _))
            throw new NotSupportedException($"方法WithBy只支持类对象参数，不支持基础类型参数, insertObj类型: {insertObjType.FullName}");

        this.Visitor.WithBy(insertObj);
        return this;
    }
    public virtual IBulkContinuedCreate WithBy(bool condition, object insertObj)
    {
        if (!condition) return this;
        return this.WithBy(insertObj);
    }
    public virtual IBulkContinuedCreate WithBy(string fieldName, object fieldValue)
    {
        if (string.IsNullOrEmpty(fieldName))
            throw new ArgumentNullException(nameof(fieldName));
        if (fieldValue == null)
            throw new ArgumentNullException(nameof(fieldValue));
        this.Visitor.WithByField(fieldName, fieldValue);
        return this;
    }
    public virtual IBulkContinuedCreate WithBy(bool condition, string fieldName, object fieldValue)
    {
        if (!condition) return this;
        return this.WithBy(fieldName, fieldValue);
    }
    #endregion
}
public class ResultCreated<TResult> : DialectProvider, IResultCommand<TResult>
{
    #region Properties
    public ICreateVisitor Visitor { get; protected set; }
    #endregion

    #region Constructor
    public ResultCreated(DbContext dbContext, ICreateVisitor visitor)
    {
        this.DbContext = dbContext;
        this.Visitor = visitor;
    }
    #endregion

    #region WithRawSql
    public new IResultCommand<TResult> WithLeadingSql(string rawSql)
    {
        base.WithLeadingSql(rawSql);
        return this;
    }
    public new IResultCommand<TResult> WithTrailingSql(string rawSql)
    {
        base.WithTrailingSql(rawSql);
        return this;
    }
    #endregion

    #region Execute
    public TResult Execute()
    {
        (var isNeedClose, var connection, var command, var readerFields) = this.CreateExecuteCommand(this.Visitor);
        var result = this.QuerySingle<TResult>(isNeedClose, connection, command, readerFields);
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    public async Task<TResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        (var isNeedClose, var connection, var command, var readerFields) = this.CreateExecuteCommand(this.Visitor);
        var result = await this.QuerySingleAsync<TResult>(isNeedClose, connection, command, readerFields, cancellationToken);
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    #endregion

    #region ToSql
    public virtual string ToSql(out List<IDbDataParameter> dbParameters)
    {
        var sql = this.BuildSql(this.Visitor, out dbParameters, out _);
        this.Visitor.Dispose();
        this.Visitor = null;
        return sql;
    }
    #endregion
}
public class BulkResultCreated<TResult> : DialectProvider, IBulkResultCommand<TResult>
{
    #region Properties
    public ICreateVisitor Visitor { get; protected set; }
    #endregion

    #region Constructor
    public BulkResultCreated(DbContext dbContext, ICreateVisitor visitor)
    {
        this.DbContext = dbContext;
        this.Visitor = visitor;
    }
    #endregion

    #region WithRawSql
    public new IBulkResultCommand<TResult> WithLeadingSql(string rawSql)
    {
        base.WithLeadingSql(rawSql);
        return this;
    }
    public new IBulkResultCommand<TResult> WithTrailingSql(string rawSql)
    {
        base.WithTrailingSql(rawSql);
        return this;
    }
    #endregion

    #region Execute
    public List<TResult> Execute()
    {
        (var isNeedClose, var connection, var command, var readerFields) = this.CreateExecuteCommand(this.Visitor);
        var result = this.Query<TResult>(isNeedClose, connection, command, readerFields);
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    public async Task<List<TResult>> ExecuteAsync(CancellationToken cancellationToken)
    {
        (var isNeedClose, var connection, var command, var readerFields) = this.CreateExecuteCommand(this.Visitor);
        var result = await this.QueryAsync<TResult>(isNeedClose, connection, command, readerFields, cancellationToken);
        this.Visitor.Dispose();
        this.Visitor = null;
        return result;
    }
    #endregion

    #region ToSql
    public virtual string ToSql(out List<IDbDataParameter> dbParameters)
    {
        var sql = this.BuildSql(this.Visitor, out dbParameters, out _);
        this.Visitor.Dispose();
        this.Visitor = null;
        return sql;
    }
    #endregion
}

public class Create<TEntity> : Create, ICreate<TEntity>
{
    #region Constructor
    public Create(DbContext dbContext)
        : base(typeof(TEntity), dbContext) { }
    #endregion

    #region Sharding
    public new ICreate<TEntity> UseTable(string tableName)
    {
        base.UseTable(tableName);
        return this;
    }
    public new ICreate<TEntity> UseTableBy(params object[] fieldValues)
    {
        base.UseTableBy(fieldValues);
        return this;
    }
    public new ICreate<TEntity> UseTable(Func<object, string> tableNameGetter)
    {
        base.UseTable(tableNameGetter);
        return this;
    }
    #endregion

    #region UseTableSchema
    public new ICreate<TEntity> UseTableSchema(string tableSchema)
    {
        base.UseTableSchema(tableSchema);
        return this;
    }
    #endregion

    #region WithTableTrailing
    public new ICreate<TEntity> WithTableTrailing(string rawSql)
    {
        base.WithTableTrailing(rawSql);
        return this;
    }
    #endregion

    #region WithBy
    public new IContinuedCreate<TEntity> WithBy(object insertObj)
    {
        base.WithBy(insertObj);
        return this.ormProvider.NewContinuedCreate<TEntity>(this.DbContext, this.Visitor);
    }
    #endregion

    #region WithBulk
    public new IBulkContinuedCreate<TEntity> WithBulk(IEnumerable insertObjs, int bulkCount = 500)
    {
        base.WithBulk(insertObjs, bulkCount);
        return this.ormProvider.NewBulkContinuedCreate<TEntity>(this.DbContext, this.Visitor);
    }
    #endregion  
}
public class ContinuedCreate<TEntity> : ContinuedCreate, IContinuedCreate<TEntity>
{
    #region Constructor
    public ContinuedCreate(DbContext dbContext, ICreateVisitor visitor)
        : base(dbContext, visitor) { }
    #endregion

    #region WithBy
    public new IContinuedCreate<TEntity> WithBy(string fieldName, object fieldValue)
    {
        base.WithBy(fieldName, fieldValue);
        return this;
    }
    public new IContinuedCreate<TEntity> WithBy(bool condition, string fieldName, object fieldValue)
    {
        base.WithBy(condition, fieldName, fieldValue);
        return this;
    }
    public virtual IContinuedCreate<TEntity> WithBy<TField>(Expression<Func<TEntity, TField>> fieldSelector, object fieldValue)
    {
        if (fieldSelector == null)
            throw new ArgumentNullException(nameof(fieldSelector));
        this.Visitor.WithByFieldExpr(fieldSelector, fieldValue);
        return this;
    }
    public virtual IContinuedCreate<TEntity> WithBy<TField>(bool condition, Expression<Func<TEntity, TField>> fieldSelector, object fieldValue)
    {
        if (!condition) return this;
        return this.WithBy(fieldSelector, fieldValue);
    }
    #endregion
}
public class BulkContinuedCreate<TEntity> : BulkContinuedCreate, IBulkContinuedCreate<TEntity>
{
    #region Constructor
    public BulkContinuedCreate(DbContext dbContext, ICreateVisitor visitor)
        : base(dbContext, visitor) { }
    #endregion

    #region WithBy
    public new IBulkContinuedCreate<TEntity> WithBy(object insertObj)
    {
        base.WithBy(insertObj);
        return this;
    }
    public new IBulkContinuedCreate<TEntity> WithBy(bool condition, object insertObj)
    {
        base.WithBy(condition, insertObj);
        return this;
    }
    public new IBulkContinuedCreate<TEntity> WithBy(string fieldName, object fieldValue)
    {
        base.WithBy(fieldName, fieldValue);
        return this;
    }
    public new IBulkContinuedCreate<TEntity> WithBy(bool condition, string fieldName, object fieldValue)
    {
        base.WithBy(condition, fieldName, fieldValue);
        return this;
    }
    public IBulkContinuedCreate<TEntity> WithBy<TField>(Expression<Func<TEntity, TField>> fieldSelector, object fieldValue)
    {
        if (fieldSelector == null)
            throw new ArgumentNullException(nameof(fieldSelector));
        this.Visitor.WithByFieldExpr(fieldSelector, fieldValue);
        return this;
    }
    public IBulkContinuedCreate<TEntity> WithBy<TField>(bool condition, Expression<Func<TEntity, TField>> fieldSelector, object fieldValue)
    {
        if (!condition) return this;
        return this.WithBy(fieldSelector, fieldValue);
    }
    #endregion
}
public class FromCreated : Created, IFromCreate
{
    #region Constructor
    public FromCreated(DbContext dbContext, ICreateVisitor visitor)
        : base(dbContext, visitor) { }
    #endregion

    #region Sharding
    public virtual IFromCreate UseTable(string tableName)
    {
        this.Visitor.UseTable(this.Visitor.Tables[0], tableName);
        return this;
    }
    public virtual IFromCreate UseTableBy(params object[] fieldValues)
    {
        this.Visitor.UseTableBy(TableUsageMode.WriteOnly, this.Visitor.Tables[0], fieldValues);
        return this;
    }
    public virtual IFromCreate UseTable(Func<object, string> tableNameGetter)
    {
        this.Visitor.UseTable(this.Visitor.Tables[0], tableNameGetter);
        return this;
    }
    #endregion

    #region UseTableSchema
    public virtual IFromCreate UseTableSchema(string tableSchema)
    {
        this.Visitor.UseTableSchema(this.Visitor.Tables[0], tableSchema);
        return this;
    }
    #endregion

    #region WithTableTrailing
    public virtual IFromCreate WithTableTrailing(string rawSql)
    {
        this.Visitor.WithTableTrailing(this.Visitor.Tables[0], rawSql);
        return this;
    }
    #endregion
}
public class FromCreated<TEntity> : FromCreated, IFromCreate<TEntity>
{
    #region Constructor
    public FromCreated(DbContext dbContext, ICreateVisitor visitor)
        : base(dbContext, visitor) { }
    #endregion

    #region Sharding
    public new IFromCreate<TEntity> UseTable(string tableName)
    {
        base.UseTable(tableName);
        return this;
    }
    public new IFromCreate<TEntity> UseTableBy(params object[] fieldValues)
    {
        base.UseTableBy(fieldValues);
        return this;
    }
    public new IFromCreate<TEntity> UseTable(Func<object, string> tableNameGetter)
    {
        base.UseTable(tableNameGetter);
        return this;
    }
    #endregion

    #region UseTableSchema
    public new IFromCreate<TEntity> UseTableSchema(string tableSchema)
    {
        base.UseTableSchema(tableSchema);
        return this;
    }
    #endregion

    #region WithTableTrailing
    public new IFromCreate<TEntity> WithTableTrailing(string rawSql)
    {
        base.UseTableSchema(rawSql);
        return this;
    }
    #endregion
}