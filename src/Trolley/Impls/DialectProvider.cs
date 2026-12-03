using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Trolley;

public class DialectProvider
{
    protected char tableAliasStart = 'a';
    protected internal string dbKey => this.DbContext.DbKey;
    protected internal TheaDatabase database => this.DbContext.Database;
    protected internal ITheaConnection connection => this.DbContext.Connection;
    protected internal ITheaTransaction transaction => this.DbContext.Transaction;
    protected internal IOrmProvider ormProvider => this.DbContext.OrmProvider;
    protected internal IEntityMapProvider entityMapProvider => this.DbContext.EntityMapProvider;
    protected internal ITableShardingProvider tableShardingProvider => this.database.TableShardingProvider;
    protected internal IDbInterceptor interceptor => this.DbContext.Interceptor;
    protected internal OrmDbFactoryOptions options => this.DbContext.Options;
    protected internal bool isNeedClose => this.transaction == null;

    #region Properties
    public IOrmDbFactory DbFactory => OrmDbFactory.Instance;
    public DbContext DbContext { get; set; }
    public string HeadRawSql { get; set; }
    public string TailRawSql { get; set; }
    #endregion

    #region WithRawSql
    public virtual void WithLeadingSql(string rawSql)
    {
        if (string.IsNullOrEmpty(rawSql))
            throw new ArgumentNullException(nameof(rawSql));
        this.HeadRawSql = rawSql;
    }
    public virtual void WithTrailingSql(string rawSql)
    {
        if (string.IsNullOrEmpty(rawSql))
            throw new ArgumentNullException(nameof(rawSql));
        this.TailRawSql = rawSql;
    }
    #endregion

    #region UseMasterCommand/UseSlaveCommand
    public (bool, ITheaConnection, ITheaCommand) UseMasterCommand()
    {
        ITheaConnection connection;
        ITheaCommand command;
        if (this.transaction != null)
            connection = this.connection;
        else
        {
            var connString = this.database.Select();
            connection = this.CreateConnection(connString);
        }
        this.interceptor?.CommandCreating(connection);
        command = connection.CreateCommand();
        if (this.interceptor != null)
        {
            command = this.interceptor.CommandCreated(command);
            command.Interceptor = this.interceptor;
        }
        command.CommandTimeout = this.options.CommandTimeout;
        command.Transaction = this.transaction;

        return (this.isNeedClose, connection, command);
    }
    public ITheaCommand CreateMasterCommand()
    {
        this.interceptor?.CommandCreating(this.connection);
        var command = this.ormProvider.CreateCommand();
        if (this.interceptor != null)
        {
            command = this.interceptor.CommandCreated(command);
            command.Interceptor = this.interceptor;
        }
        command.CommandTimeout = this.options.CommandTimeout;
        command.Transaction = this.transaction;
        return command;
    }
    public (bool, ITheaConnection, ITheaCommand) UseMasterCommand(ITheaCommand command)
    {
        ITheaConnection connection;
        if (this.transaction != null)
        {
            connection = this.connection;
            command.Connection = connection;
        }
        else
        {
            if (command.Connection != null)
                connection = command.Connection;
            else
            {
                var connString = this.database.Select();
                connection = this.CreateConnection(connString);
                command.Connection = connection;
            }
        }
        command.CommandTimeout = this.options.CommandTimeout;
        command.Transaction = this.transaction;
        command.Interceptor = this.interceptor;
        return (this.isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand) UseSlaveCommand()
    {
        ITheaConnection connection;
        ITheaCommand command;
        if (this.transaction != null)
            connection = this.connection;
        else
        {
            var connString = this.database.SelectSlave();
            connection = this.CreateConnection(connString);
        }
        this.interceptor?.CommandCreating(connection);
        command = connection.CreateCommand();
        if (this.interceptor != null)
        {
            command = this.interceptor.CommandCreated(command);
            command.Interceptor = this.interceptor;
        }
        command.CommandTimeout = this.options.CommandTimeout;
        command.Transaction = this.transaction;
        return (this.isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand, ReusableList<ReaderField>) UseSlaveCommand(IQueryVisitor visitor)
    {
        (var isNeedClose, var connection, var command) = this.UseSlaveCommand();
        var sql = this.BuildSql(visitor, out var dbParameters, out var readerFields);
        command.CommandText = sql;
        if (dbParameters != null && dbParameters.Count > 0)
            dbParameters.ForEach(f => command.Parameters.Add(f));
        this.Initialize(command);
        return (isNeedClose, connection, command, readerFields);
    }
    public (bool, ITheaConnection, ITheaCommand, ReusableList<ReaderField>) UseSlaveCommand(IQueryVisitor visitor, Expression defaultExpr)
    {
        (var isNeedClose, var connection, var command) = this.UseSlaveCommand();
        visitor.SelectDefault(defaultExpr);
        var sql = this.BuildSql(visitor, out var dbParameters, out var readerFields);
        command.CommandText = sql;
        if (dbParameters != null && dbParameters.Count > 0)
            dbParameters.ForEach(f => command.Parameters.Add(f));
        if (this.interceptor != null)
            command = this.interceptor.CommandInitialized(command);
        return (isNeedClose, connection, command, readerFields);
    }
    public (bool, ITheaConnection, ITheaCommand) UseSlaveCommand(ITheaCommand command)
    {
        ITheaConnection connection;
        if (this.transaction != null)
        {
            connection = this.connection;
            command.Connection = connection;
        }
        else
        {
            if (command.Connection != null)
                connection = command.Connection;
            else
            {
                var connString = this.database.SelectSlave();
                connection = this.CreateConnection(connString);
                this.interceptor?.CommandCreating(connection);
                command.Connection = connection;
            }
        }
        if (this.interceptor != null)
            command = this.interceptor.CommandCreated(command);
        command.CommandTimeout = this.options.CommandTimeout;
        command.Transaction = this.transaction;
        command.Interceptor = this.interceptor;
        return (this.isNeedClose, connection, command);
    }
    private ITheaConnection CreateConnection(string connectionString)
    {
        this.interceptor?.ConnectionCreating();
        var connection = this.ormProvider.CreateConnection(this.dbKey, connectionString);
        if (this.interceptor != null)
        {
            connection = this.interceptor.ConnectionCreated(connection);
            connection.Interceptor = this.interceptor;
        }
        return connection;
    }
    #endregion

    #region CreateQueryVisitor
    public IQueryVisitor CreateQueryVisitor(ITheaCommand command)
        => this.ormProvider.NewQueryVisitor(this.DbContext, this.tableAliasStart, command.Parameters);
    #endregion

    #region CreateQueryCommand
    public (bool, ITheaConnection, ITheaCommand) CreateQueryCommand(string rawSql, CommandType commandType)
    {
        if (string.IsNullOrEmpty(rawSql))
            throw new ArgumentNullException(nameof(rawSql));
        (var isNeedClose, var connection, var command) = this.UseSlaveCommand();
        command.CommandText = rawSql;
        command.CommandType = commandType;
        return (isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand) CreateQueryCommand(string rawSql, object parameters, CommandType commandType)
    {
        if (string.IsNullOrEmpty(rawSql))
            throw new ArgumentNullException(nameof(rawSql));
        if (parameters == null)
            throw new ArgumentNullException(nameof(parameters));
        var whereObjType = parameters.GetType();
        if (parameters is List<IDbDataParameter> dbParameters)
            return CreateQueryCommand(rawSql, dbParameters, commandType);
        if (!whereObjType.IsEntityType(out _))
            throw new NotSupportedException("不支持的参数类型，此方法的parameters参数，支持实体类型参数，命名、匿名对象或是字典对象");

        (var isNeedClose, var connection, var command) = this.UseSlaveCommand();
        var commandInitializer = RepositoryHelper.BuildRawSqlCommandInitializer(this.ormProvider, rawSql, parameters);
        commandInitializer.Invoke(command.Parameters, this.ormProvider, parameters);
        command.CommandText = rawSql;
        command.CommandType = commandType;
        return (isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand) CreateQueryCommand(string rawSql, List<IDbDataParameter> parameters, CommandType commandType)
    {
        if (string.IsNullOrEmpty(rawSql))
            throw new ArgumentNullException(nameof(rawSql));
        if (parameters == null || parameters.Count == 0)
            throw new ArgumentNullException(nameof(parameters));
        (var isNeedClose, var connection, var command) = this.UseSlaveCommand();
        command.CommandText = rawSql;
        command.CommandType = commandType;
        parameters.ForEach(f => command.Parameters.Add(f));
        return (isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand) CreateQueryByCommand(Type entityType, object whereObjs, bool isUseKey, bool isBulk)
    {
        (var isNeedClose, var connection, var command) = this.UseSlaveCommand();
        if (whereObjs == null)
        {
            var entityMapper = this.entityMapProvider.GetEntityMap(entityType);
            command.CommandText = $"SELECT * FROM {this.ormProvider.GetTableName(entityMapper.TableName)}";
        }
        else
        {
            var commandInitializer = RepositoryHelper.BuildWhereCommandInitializer(this.DbContext, entityType, whereObjs, 1, isUseKey, false, isBulk);
            command.CommandText = commandInitializer.Invoke(command.Parameters, this.DbContext, whereObjs);
        }
        return (isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand) CreateExistsCommand(Type entityType, object whereObjs, bool isUseKey, bool isBulk)
    {
        (var isNeedClose, var connection, var command) = this.UseSlaveCommand();
        if (whereObjs == null)
        {
            var entityMapper = this.entityMapProvider.GetEntityMap(entityType);
            command.CommandText = $"SELECT 1 FROM {this.ormProvider.GetTableName(entityMapper.TableName)} LIMIT 1";
        }
        else
        {
            var commandInitializer = RepositoryHelper.BuildWhereCommandInitializer(this.DbContext, entityType, whereObjs, 2, isUseKey, false, isBulk);
            command.CommandText = commandInitializer.Invoke(command.Parameters, this.DbContext, whereObjs);
        }
        return (isNeedClose, connection, command);
    }
    #endregion

    #region BuildSql
    public string BuildSql(IQueryVisitor visitor, out List<IDbDataParameter> dbParameters, out ReusableList<ReaderField> readerFields)
    {
        var sql = visitor.BuildSql(out dbParameters, out readerFields);
        if (!string.IsNullOrEmpty(this.HeadRawSql))
            sql = this.HeadRawSql + sql;
        if (!string.IsNullOrEmpty(this.TailRawSql))
            sql += this.TailRawSql;
        return sql;
    }
    public string BuildSql(ICommandVisitor visitor, out List<IDbDataParameter> dbParameters, out ReusableList<ReaderField> readerFields)
    {
        var sql = visitor.BuildSql(out readerFields);
        if (!string.IsNullOrEmpty(this.HeadRawSql))
            sql = this.HeadRawSql + sql;
        if (!string.IsNullOrEmpty(this.TailRawSql))
            sql += this.TailRawSql;
        var command = visitor.Command;
        if (command.Parameters != null && command.Parameters.Count > 0)
            dbParameters = command.Parameters.Cast<IDbDataParameter>().ToList();
        else dbParameters = null;
        return sql;
    }
    #endregion

    #region QueryScalar
    public TResult QueryScalar<TResult>(bool isNeedClose, ITheaConnection connection, ITheaCommand command)
    {
        this.Initialize(command);
        connection.Open();
        TResult result = default;
        var objResult = command.ExecuteScalar();
        if (objResult != null && objResult is not DBNull)
            result = (TResult)Convert.ChangeType(objResult, typeof(TResult));

        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        return result;
    }
    public async Task<TResult> QueryScalarAsync<TResult>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, CancellationToken cancellationToken = default)
    {
        await connection.OpenAsync(cancellationToken);
        TResult result = default;
        var objResult = await command.ExecuteScalarAsync(cancellationToken);
        if (objResult != null && objResult is not DBNull)
            result = (TResult)Convert.ChangeType(objResult, typeof(TResult));

        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        return result;
    }
    #endregion

    #region QuerySingle
    public TTarget QuerySingle<TTarget>(bool isNeedClose, ITheaConnection connection, ITheaCommand command)
    {
        this.Initialize(command);
        connection.Open();
        var behavior = CommandBehavior.Default | CommandBehavior.SingleResult | CommandBehavior.SingleRow;
        using var reader = command.ExecuteReader(behavior);
        var deserializer = reader.GetReaderDeserializer(typeof(TTarget), this.DbContext);
        TTarget result = default;
        if (reader.Read())
            result = (TTarget)deserializer.Invoke(reader);
        reader.Dispose();
        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        return result;
    }
    public async Task<TTarget> QuerySingleAsync<TTarget>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, CancellationToken cancellationToken = default)
    {
        this.Initialize(command);
        await connection.OpenAsync(cancellationToken);
        var behavior = CommandBehavior.Default | CommandBehavior.SingleResult | CommandBehavior.SingleRow;
        using var reader = await command.ExecuteReaderAsync(behavior, cancellationToken);
        var deserializer = reader.GetReaderDeserializer(typeof(TTarget), this.DbContext);
        TTarget result = default;
        if (await reader.ReadAsync(cancellationToken))
            result = (TTarget)deserializer.Invoke(reader);
        await reader.DisposeAsync();
        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        return result;
    }
    public TTarget QuerySingle<TTarget>(IQueryVisitor visitor)
    {
        var entityType = typeof(TTarget);
        Expression<Func<TTarget, TTarget>> defaultExpr = f => f;
        (var isNeedClose, var connection, var command, var readerFields) = this.UseSlaveCommand(visitor, defaultExpr);

        connection.Open();
        var behavior = CommandBehavior.Default | CommandBehavior.SingleResult | CommandBehavior.SingleRow;
        var reader = command.ExecuteReader(behavior);
        TTarget result = default;
        var deserializer = reader.GetReaderDeserializer(entityType, this.DbContext, readerFields);
        if (reader.Read()) result = (TTarget)deserializer.Invoke(reader, readerFields);
        if (visitor.BuildIncludeSql(entityType, result, false, out var sql))
        {
            reader.Dispose();
            this.Initialize(command, visitor, sql);
            reader = command.ExecuteReader();
            visitor.SetIncludeValues(entityType, result, reader, false);
        }

        reader.Dispose();
        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        visitor.Dispose();
        return result;
    }
    public async Task<TTarget> QuerySingleAsync<TTarget>(IQueryVisitor visitor, CancellationToken cancellationToken = default)
    {
        var entityType = typeof(TTarget);
        Expression<Func<TTarget, TTarget>> defaultExpr = f => f;
        (var isNeedClose, var connection, var command, var readerFields) = this.UseSlaveCommand(visitor, defaultExpr);

        await connection.OpenAsync(cancellationToken);
        var behavior = CommandBehavior.Default | CommandBehavior.SingleResult | CommandBehavior.SingleRow;
        var reader = command.ExecuteReader(behavior);
        TTarget result = default;
        var deserializer = reader.GetReaderDeserializer(entityType, this.DbContext, readerFields);
        if (await reader.ReadAsync(cancellationToken))
            result = (TTarget)deserializer.Invoke(reader, readerFields);

        if (visitor.BuildIncludeSql(entityType, result, false, out var sql))
        {
            await reader.DisposeAsync();
            this.Initialize(command, visitor, sql);
            reader = await command.ExecuteReaderAsync(cancellationToken);
            visitor.SetIncludeValues(entityType, result, reader, false);
        }
        await reader.DisposeAsync();
        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        visitor.Dispose();
        return result;
    }
    public TTarget QuerySingle<TTarget>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, ReusableList<ReaderField> readerFields)
    {
        this.Initialize(command);
        connection.Open();
        var behavior = CommandBehavior.Default | CommandBehavior.SingleResult | CommandBehavior.SingleRow;
        using var reader = command.ExecuteReader(behavior);
        var deserializer = reader.GetReaderDeserializer(typeof(TTarget), this.DbContext, readerFields);
        TTarget result = default;
        if (reader.Read())
            result = (TTarget)deserializer.Invoke(reader, readerFields);
        reader.Dispose();
        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        return result;
    }
    public async Task<TTarget> QuerySingleAsync<TTarget>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, ReusableList<ReaderField> readerFields, CancellationToken cancellationToken = default)
    {
        this.Initialize(command);
        await connection.OpenAsync(cancellationToken);
        var behavior = CommandBehavior.Default | CommandBehavior.SingleResult | CommandBehavior.SingleRow;
        using var reader = await command.ExecuteReaderAsync(behavior, cancellationToken);
        var deserializer = reader.GetReaderDeserializer(typeof(TTarget), this.DbContext, readerFields);
        TTarget result = default;
        if (await reader.ReadAsync(cancellationToken))
            result = (TTarget)deserializer.Invoke(reader, readerFields);
        await reader.DisposeAsync();
        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        return result;
    }
    #endregion

    #region Query
    public List<TTarget> Query<TTarget>(bool isNeedClose, ITheaConnection connection, ITheaCommand command)
    {
        this.Initialize(command);
        connection.Open();
        using var reader = command.ExecuteReader();
        var deserializer = reader.GetReaderDeserializer(typeof(TTarget), this.DbContext);
        var result = new List<TTarget>();
        while (reader.Read())
            result.Add((TTarget)deserializer.Invoke(reader));
        reader.Dispose();
        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        return result;
    }
    public async Task<List<TTarget>> QueryAsync<TTarget>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, CancellationToken cancellationToken = default)
    {
        this.Initialize(command);
        await connection.OpenAsync(cancellationToken);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var deserializer = reader.GetReaderDeserializer(typeof(TTarget), this.DbContext);
        var result = new List<TTarget>();
        while (await reader.ReadAsync(cancellationToken))
            result.Add((TTarget)deserializer.Invoke(reader));
        await reader.DisposeAsync();
        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        return result;
    }
    public List<TTarget> Query<TTarget>(IQueryVisitor visitor)
    {
        var entityType = typeof(TTarget);
        Expression<Func<TTarget, TTarget>> defaultExpr = f => f;
        (var isNeedClose, var connection, var command, var readerFields) = this.UseSlaveCommand(visitor, defaultExpr);

        connection.Open();
        var reader = command.ExecuteReader();
        var deserializer = reader.GetReaderDeserializer(entityType, this.DbContext, readerFields);
        var result = new List<TTarget>();
        while (reader.Read())
            result.Add((TTarget)deserializer.Invoke(reader, readerFields));

        if (visitor.BuildIncludeSql(entityType, result, true, out var sql))
        {
            reader.Dispose();
            this.Initialize(command, visitor, sql);
            reader = command.ExecuteReader();
            visitor.SetIncludeValues(entityType, result, reader, true);
        }

        reader.Dispose();
        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        visitor.Dispose();
        return result;
    }
    public async Task<List<TTarget>> QueryAsync<TTarget>(IQueryVisitor visitor, CancellationToken cancellationToken = default)
    {
        var entityType = typeof(TTarget);
        Expression<Func<TTarget, TTarget>> defaultExpr = f => f;
        (var isNeedClose, var connection, var command, var readerFields) = this.UseSlaveCommand(visitor, defaultExpr);

        await connection.OpenAsync(cancellationToken);
        var reader = await command.ExecuteReaderAsync(cancellationToken);
        var deserializer = reader.GetReaderDeserializer(entityType, this.DbContext, readerFields);
        var result = new List<TTarget>();
        while (await reader.ReadAsync(cancellationToken))
            result.Add((TTarget)deserializer.Invoke(reader, readerFields));

        if (visitor.BuildIncludeSql(entityType, result, true, out var sql))
        {
            await reader.DisposeAsync();
            this.Initialize(command, visitor, sql);
            reader = await command.ExecuteReaderAsync(cancellationToken);
            visitor.SetIncludeValues(entityType, result, reader, true);
        }

        await reader.DisposeAsync();
        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        visitor.Dispose();
        return result;
    }
    public List<TTarget> Query<TTarget>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, ReusableList<ReaderField> readerFields)
    {
        var entityType = typeof(TTarget);
        this.Initialize(command);
        connection.Open();
        var reader = command.ExecuteReader();
        var deserializer = reader.GetReaderDeserializer(entityType, this.DbContext, readerFields);
        var result = new List<TTarget>();
        while (reader.Read())
            result.Add((TTarget)deserializer.Invoke(reader, readerFields));
        reader.Dispose();
        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        return result;
    }
    public async Task<List<TTarget>> QueryAsync<TTarget>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, ReusableList<ReaderField> readerFields, CancellationToken cancellationToken = default)
    {
        var entityType = typeof(TTarget);
        this.Initialize(command);
        await connection.OpenAsync(cancellationToken);
        var reader = await command.ExecuteReaderAsync(cancellationToken);
        var deserializer = reader.GetReaderDeserializer(entityType, this.DbContext, readerFields);
        var result = new List<TTarget>();
        while (await reader.ReadAsync(cancellationToken))
            result.Add((TTarget)deserializer.Invoke(reader, readerFields));
        await reader.DisposeAsync();
        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        return result;
    }
    #endregion

    #region QueryPage
    public IPagedList<TTarget> QueryPage<TTarget>(IQueryVisitor visitor)
    {
        var entityType = typeof(TTarget);
        var result = new PagedList<TTarget> { Data = new List<TTarget>() };
        Expression<Func<TTarget, TTarget>> defaultExpr = f => f;
        visitor.IsNeedPaging = true;
        (var isNeedClose, var connection, var command, var readerFields) = this.UseSlaveCommand(visitor, defaultExpr);

        connection.Open();
        var reader = command.ExecuteReader();
        if (reader.Read()) result.TotalCount = reader.GetFieldValue<int>(0);
        result.PageNumber = visitor.PageNumber;
        result.PageSize = visitor.PageSize;

        reader.NextResult();
        var deserializer = reader.GetReaderDeserializer(typeof(TTarget), this.DbContext, readerFields);
        while (reader.Read())
            result.Data.Add((TTarget)deserializer.Invoke(reader, readerFields));
        result.Count = result.Data.Count;
        if (visitor.BuildIncludeSql(entityType, result.Data, true, out var sql))
        {
            reader.Dispose();
            this.Initialize(command, visitor, sql);
            reader = command.ExecuteReader();
            visitor.SetIncludeValues(entityType, result.Data, reader, true);
        }

        reader.Dispose();
        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        visitor.Dispose();
        return result;
    }
    public async Task<IPagedList<TTarget>> QueryPageAsync<TTarget>(IQueryVisitor visitor, CancellationToken cancellationToken = default)
    {
        var entityType = typeof(TTarget);
        var result = new PagedList<TTarget> { Data = new List<TTarget>() };
        Expression<Func<TTarget, TTarget>> defaultExpr = f => f;
        visitor.IsNeedPaging = true;
        (var isNeedClose, var connection, var command, var readerFields) = this.UseSlaveCommand(visitor, defaultExpr);

        await connection.OpenAsync(cancellationToken);
        var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (await reader.ReadAsync(cancellationToken))
            result.TotalCount = await reader.GetFieldValueAsync<int>(0, cancellationToken);
        result.PageNumber = visitor.PageNumber;
        result.PageSize = visitor.PageSize;

        await reader.NextResultAsync(cancellationToken);
        var deserializer = reader.GetReaderDeserializer(typeof(TTarget), this.DbContext, readerFields);
        while (await reader.ReadAsync(cancellationToken))
            result.Data.Add((TTarget)deserializer.Invoke(reader, readerFields));

        result.Count = result.Data.Count;
        if (visitor.BuildIncludeSql(entityType, result.Data, true, out var sql))
        {
            await reader.DisposeAsync();
            this.Initialize(command, visitor, sql);
            reader = await command.ExecuteReaderAsync(cancellationToken);
            await visitor.SetIncludeValuesAsync(entityType, result.Data, reader, true, cancellationToken);
        }

        await reader.DisposeAsync();
        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        visitor.Dispose();
        return result;
    }
    #endregion

    #region Exists
    public bool Exists(bool isNeedClose, ITheaConnection connection, ITheaCommand command)
    {
        connection.Open();
        var objResult = command.ExecuteScalar();
        var result = objResult != null && objResult is not DBNull;
        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        return result;
    }
    public async Task<bool> ExistsAsync(bool isNeedClose, ITheaConnection connection, ITheaCommand command, CancellationToken cancellationToken = default)
    {
        await connection.OpenAsync(cancellationToken);
        var objResult = await command.ExecuteScalarAsync(cancellationToken);
        var result = objResult != null && objResult is not DBNull;
        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        return result;
    }
    #endregion

    #region CreateInsertCommand
    public (bool, ITheaConnection, ITheaCommand) CreateInsertCommand(Type entityType, object insertObj, bool hasIdentity)
    {
        if (insertObj == null)
            throw new ArgumentNullException(nameof(insertObj));

        (var isNeedClose, var connection, var command) = this.UseMasterCommand();
        if (insertObj is IDictionary<string, object> dict)
        {
            var entityMapper = this.entityMapProvider.GetEntityMap(entityType);
            int index = 0;
            var fieldsBuilder = new StringBuilder();
            var valuesBuilder = new StringBuilder();
            foreach (var key in dict.Keys)
            {
                if (!entityMapper.TryGetMemberMap(key, out var memberMapper) || memberMapper.IsIgnore
                    || memberMapper.IsAutoIncrement || memberMapper.IsNavigation
                    || memberMapper.IsIgnoreInsert || memberMapper.IsRowVersion)
                    continue;

                var fieldValue = dict[key];
                var parameterName = $"{this.ormProvider.ParameterPrefix}{memberMapper.MemberName}";
                if (index > 0)
                {
                    fieldsBuilder.Append(',');
                    valuesBuilder.Append(',');
                }
                fieldsBuilder.Append(this.ormProvider.GetFieldName(memberMapper.FieldName));
                valuesBuilder.Append(parameterName);
                if (fieldValue == null)
                    fieldValue = DBNull.Value;
                else if (memberMapper.TypeHandler != null)
                    fieldValue = memberMapper.TypeHandler.ToFieldValue(fieldValue);
                else
                {
                    var targetType = memberMapper.MappedTargetType;
                    var fieldValueType = fieldValue.GetType();
                    if (fieldValueType != targetType)
                    {
                        var myValueGetter = this.ormProvider.GetParameterValueGetter(fieldValueType, targetType, !memberMapper.IsRequired, this.options);
                        fieldValue = myValueGetter.Invoke(fieldValue);
                    }
                }
                command.Parameters.Add(this.ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue));
                index++;
            }
            command.CommandText = $"INSERT INTO {this.ormProvider.GetTableName(entityMapper.TableName)} ({fieldsBuilder.ToString()}) VALUES ({valuesBuilder.ToString()})";
            if (hasIdentity)
            {
                var keyFieldName = this.ormProvider.GetFieldName(entityMapper.KeyMembers[0].FieldName);
                command.CommandText += this.ormProvider.GetIdentitySql(keyFieldName);
            }
        }
        else
        {
            if (insertObj is IEnumerable && insertObj is not string)
                throw new NotSupportedException("此方法只支持单条数据插入");

            var parameterType = insertObj.GetType();
            var commandInitializer = RepositoryHelper.BuildTypedCommandInitializer(this.DbContext, entityType, parameterType, 1, true, hasIdentity, null, null)
                as Func<IDataParameterCollection, DbContext, object, string>;
            command.CommandText = commandInitializer.Invoke(command.Parameters, this.DbContext, insertObj);
        }
        return (isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand, string, Action<IDataParameterCollection, StringBuilder, DbContext, object, string>)
        CreateInsertBulkCommand(Type entityType, IEnumerable insertObjs, int bulkCount)
    {
        if (insertObjs == null)
            throw new ArgumentNullException(nameof(insertObjs));
        if (bulkCount <= 0)
            throw new ArgumentOutOfRangeException("bulkCount必须大于0");

        (var isNeedClose, var connection, var command) = this.UseMasterCommand();
        object firstInsertObj = null;
        foreach (var insertObj in insertObjs)
        {
            firstInsertObj = insertObj;
            break;
        }
        var insertObjType = firstInsertObj.GetType();

        string headSql = null;
        Action<IDataParameterCollection, StringBuilder, DbContext, object, string> commandInitializer = null;
        var entityMapper = this.entityMapProvider.GetEntityMap(entityType);
        if (firstInsertObj is IDictionary<string, object> dict)
        {
            int index = 0;
            var builder = new StringBuilder();
            insertObjType = typeof(IDictionary<string, object>);
            var valueSetters = new List<Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string>>();
            builder.Append($"INSERT INTO {this.ormProvider.GetTableName(entityMapper.TableName)} (");
            foreach (var key in dict.Keys)
            {
                if (!entityMapper.TryGetMemberMap(key, out var memberMapper) || memberMapper.IsIgnore
                    || memberMapper.IsAutoIncrement || memberMapper.IsNavigation
                    || memberMapper.IsIgnoreInsert || memberMapper.IsRowVersion)
                    continue;

                if (index > 0) builder.Append(',');
                builder.Append(this.ormProvider.GetFieldName(memberMapper.FieldName));
                Func<IDictionary<string, object>, object> valueGetter = null;

                if (memberMapper.TypeHandler != null)
                    valueGetter = insertObj => memberMapper.TypeHandler.ToFieldValue(insertObj[key]);
                else
                {
                    var targetType = memberMapper.MappedTargetType;
                    var fieldValue = dict[key];
                    if (memberMapper.IsRequired)
                    {
                        if (fieldValue == null)
                            throw new Exception($"实体{entityMapper.EntityType.FullName}表，字段{memberMapper.FieldName}为必填，值不能为空");

                        var fieldValueType = fieldValue.GetType();
                        if (fieldValueType.ToUnderlyingType() != targetType)
                        {
                            var myValueGetter = this.ormProvider.GetParameterValueGetter(fieldValueType, targetType, !memberMapper.IsRequired, this.options);
                            valueGetter = insertObj => myValueGetter.Invoke(insertObj[key]);
                        }
                        else valueGetter = insertObj => insertObj[key];
                    }
                    else
                    {
                        if (fieldValue != null)
                        {
                            var fieldValueType = dict[key].GetType();
                            if (fieldValueType.ToUnderlyingType() != targetType)
                            {
                                var myValueGetter = this.ormProvider.GetParameterValueGetter(fieldValueType, targetType, !memberMapper.IsRequired, this.options);
                                valueGetter = insertObj =>
                                {
                                    var fieldValue = insertObj[key];
                                    return fieldValue == null ? memberMapper.DefaultValue : myValueGetter.Invoke(fieldValue);
                                };
                            }
                            else valueGetter = insertObj => insertObj[key] ?? memberMapper.DefaultValue;
                        }
                        else valueGetter = insertObj => insertObj[key] ?? memberMapper.DefaultValue;
                    }
                }

                Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string> valueSetter = null;
                if (index > 0)
                {
                    valueSetter = (dbParameters, builder, insertObj, suffix) =>
                    {
                        var fieldValue = valueGetter.Invoke(insertObj);
                        var parameterName = $"{this.ormProvider.ParameterPrefix}{memberMapper.MemberName}{suffix}";
                        builder.Append(',');
                        builder.Append(parameterName);
                        dbParameters.Add(this.ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue));
                    };
                }
                else
                {
                    valueSetter = (dbParameters, builder, insertObj, suffix) =>
                    {
                        var fieldValue = valueGetter.Invoke(insertObj);
                        var parameterName = $"{this.ormProvider.ParameterPrefix}{memberMapper.MemberName}{suffix}";
                        builder.Append(parameterName);
                        dbParameters.Add(this.ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue));
                    };
                }
                valueSetters.Add(valueSetter);
                index++;
            }
            builder.Append(") VALUES ");
            headSql = builder.ToString();
            builder.Clear();
            commandInitializer = (dbParameters, builder, dbContext, insertObj, suffix) =>
            {
                var dictObj = insertObj as IDictionary<string, object>;
                builder.Append('(');
                foreach (var valueSetter in valueSetters)
                    valueSetter.Invoke(dbParameters, builder, dictObj, suffix);
                builder.Append("),");
            };
        }
        else
        {
            (var fieldsSql, var typedCommandInitializer) = ((string, Action<IDataParameterCollection, StringBuilder, DbContext, string, string, object, string>))
                RepositoryHelper.BuildTypedBulkCommandInitializer(this.DbContext, entityType, insertObjType, 1, null, null);
            headSql = $"INSERT INTO {this.ormProvider.GetTableName(entityMapper.TableName)} ({fieldsSql}) VALUES ";
            commandInitializer = (dbParameters, builder, dbContext, insertObj, suffix) =>
                typedCommandInitializer.Invoke(dbParameters, builder, dbContext, "(", "),", insertObj, suffix);
        }
        return (isNeedClose, connection, command, headSql, commandInitializer);
    }
    public int CreateBulk<TEntity>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, IEnumerable insertObjs, int bulkCount,
        string headSql, Action<IDataParameterCollection, StringBuilder, DbContext, object, string> commandInitializer)
    {
        connection.Open();
        int index = 0, result = 0;
        var builder = new StringBuilder(headSql);
        foreach (var insertObj in insertObjs)
        {
            commandInitializer.Invoke(command.Parameters, builder, this.DbContext, insertObj, index.ToString());
            index++;

            if (index >= bulkCount)
            {
                builder.Remove(builder.Length - 1, 1);
                command.CommandText = builder.ToString();
                this.Initialize(command);

                result += command.ExecuteNonQuery();
                builder.Clear();
                command.Parameters.Clear();
                builder.Append(headSql);
                index = 0;
            }
        }
        if (index > 0)
        {
            builder.Remove(builder.Length - 1, 1);
            command.CommandText = builder.ToString();
            this.Initialize(command);

            result += command.ExecuteNonQuery();
            builder.Clear();
            command.Parameters.Clear();
        }

        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        return result;
    }
    public async Task<int> CreateBulkAsync<TEntity>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, IEnumerable insertObjs, int bulkCount,
        string headSql, Action<IDataParameterCollection, StringBuilder, DbContext, object, string> commandInitializer, CancellationToken cancellationToken = default)
    {
        await connection.OpenAsync(cancellationToken);
        int index = 0, result = 0;
        var builder = new StringBuilder(headSql);
        foreach (var insertObj in insertObjs)
        {
            commandInitializer.Invoke(command.Parameters, builder, this.DbContext, insertObj, index.ToString());
            index++;

            if (index >= bulkCount)
            {
                builder.Remove(builder.Length - 1, 1);
                command.CommandText = builder.ToString();
                this.Initialize(command);

                result += await command.ExecuteNonQueryAsync(cancellationToken);
                builder.Clear();
                command.Parameters.Clear();
                builder.Append(headSql);
                index = 0;
            }
        }
        if (index > 0)
        {
            builder.Remove(builder.Length - 1, 1);
            command.CommandText = builder.ToString();
            this.Initialize(command);

            result += await command.ExecuteNonQueryAsync(cancellationToken);
            builder.Clear();
            command.Parameters.Clear();
        }

        await command.DisposeAsync();
        if (isNeedClose) await connection.CloseAsync();
        return result;
    }
    #endregion

    #region CreateUpdateCommand
    public (bool, ITheaConnection, ITheaCommand) CreateUpdateCommand(Type entityType, object updateObj)
    {
        if (updateObj == null)
            throw new ArgumentNullException(nameof(updateObj));

        (var isNeedClose, var connection, var command) = this.UseMasterCommand();
        if (updateObj is IDictionary<string, object> dict)
        {
            var entityMapper = this.entityMapProvider.GetEntityMap(entityType);
            int index = 0;
            var fieldsBuilder = new StringBuilder();
            var whereBuilder = new StringBuilder();
            foreach (var key in dict.Keys)
            {
                if (!entityMapper.TryGetMemberMap(key, out var memberMapper)
                    || memberMapper.IsIgnore || memberMapper.IsNavigation
                    || memberMapper.IsIgnoreUpdate || memberMapper.IsRowVersion)
                    continue;

                var fieldValue = dict[key];
                var parameterName = $"{this.ormProvider.ParameterPrefix}{memberMapper.MemberName}";
                if (fieldsBuilder.Length > 0) fieldsBuilder.Append(',');
                if (whereBuilder.Length > 0) whereBuilder.Append(" AND ");
                var sql = $"{this.ormProvider.GetFieldName(memberMapper.FieldName)}={parameterName}";
                if (memberMapper.IsKey) whereBuilder.Append(sql);
                else fieldsBuilder.Append(sql);

                if (fieldValue == null)
                    fieldValue = DBNull.Value;
                else if (memberMapper.TypeHandler != null)
                    fieldValue = memberMapper.TypeHandler.ToFieldValue(fieldValue);
                else
                {
                    var targetType = memberMapper.MappedTargetType;
                    var fieldValueType = fieldValue.GetType();
                    if (fieldValueType != targetType)
                    {
                        var myValueGetter = this.ormProvider.GetParameterValueGetter(fieldValueType, targetType, !memberMapper.IsRequired, this.options);
                        fieldValue = myValueGetter.Invoke(fieldValue);
                    }
                }
                command.Parameters.Add(this.ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue));
                index++;
            }
            command.CommandText = $"UPDATE {this.ormProvider.GetTableName(entityMapper.TableName)} SET {fieldsBuilder.ToString()} WHERE ({whereBuilder.ToString()})";
        }
        else
        {
            if (updateObj is IEnumerable && updateObj is not string)
                throw new NotSupportedException("此方法只支持单条数据更新");

            var parameterType = updateObj.GetType();
            var commandInitializer = RepositoryHelper.BuildTypedCommandInitializer(this.DbContext, entityType, parameterType, 2, true, false, null, null)
                as Func<IDataParameterCollection, DbContext, object, string>;
            command.CommandText = commandInitializer.Invoke(command.Parameters, this.DbContext, updateObj);
        }
        return (isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand, Action<IDataParameterCollection, StringBuilder, DbContext, object, string>)
        CreateUpdateBulkCommand(Type entityType, IEnumerable updateObjs, int bulkCount)
    {
        if (updateObjs == null)
            throw new ArgumentNullException(nameof(updateObjs));
        if (bulkCount <= 0)
            throw new ArgumentOutOfRangeException("bulkCount必须大于0");

        (var isNeedClose, var connection, var command) = this.UseMasterCommand();
        object firstUpdateObj = null;
        foreach (var updateObj in updateObjs)
        {
            if (updateObj == null) throw new ArgumentNullException(nameof(updateObj));
            firstUpdateObj = updateObj;
            break;
        }
        var updateObjType = firstUpdateObj.GetType();

        Action<IDataParameterCollection, StringBuilder, DbContext, object, string> commandInitializer = null;
        if (firstUpdateObj is IDictionary<string, object> dict)
        {
            var entityMapper = this.entityMapProvider.GetEntityMap(entityType);
            var valueSetters = new List<Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string>>();
            var whereSetters = new List<Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string>>();
            foreach (var key in dict.Keys)
            {
                if (!entityMapper.TryGetMemberMap(key, out var memberMapper)
                    || memberMapper.IsIgnore || memberMapper.IsNavigation
                    || memberMapper.IsIgnoreUpdate || memberMapper.IsRowVersion)
                    continue;

                Func<IDictionary<string, object>, object> valueGetter = null;
                if (memberMapper.TypeHandler != null)
                    valueGetter = updateObj => memberMapper.TypeHandler.ToFieldValue(updateObj[key]);
                else
                {
                    var targetType = memberMapper.MappedTargetType;
                    var fieldValue = dict[key];
                    if (memberMapper.IsRequired)
                    {
                        if (fieldValue == null)
                            throw new Exception($"实体{entityMapper.EntityType.FullName}表，字段{memberMapper.FieldName}为必填，值不能为空");

                        var fieldValueType = fieldValue.GetType();
                        if (fieldValueType.ToUnderlyingType() != targetType)
                        {
                            var myValueGetter = this.ormProvider.GetParameterValueGetter(fieldValueType, targetType, !memberMapper.IsRequired, this.options);
                            valueGetter = updateObj => myValueGetter.Invoke(updateObj[key]);
                        }
                        else valueGetter = updateObj => updateObj[key];
                    }
                    else
                    {
                        if (fieldValue != null)
                        {
                            var fieldValueType = dict[key].GetType();
                            if (fieldValueType.ToUnderlyingType() != targetType)
                            {
                                var myValueGetter = this.ormProvider.GetParameterValueGetter(fieldValueType, targetType, !memberMapper.IsRequired, this.options);
                                valueGetter = updateObj =>
                                {
                                    var fieldValue = updateObj[key];
                                    return fieldValue == null ? memberMapper.DefaultValue : myValueGetter.Invoke(fieldValue);
                                };
                            }
                            else valueGetter = updateObj => updateObj[key] ?? memberMapper.DefaultValue;
                        }
                        else valueGetter = updateObj => updateObj[key] ?? memberMapper.DefaultValue;
                    }
                }

                Action<IDataParameterCollection, StringBuilder, IDictionary<string, object>, string> valueSetter = null;
                if (memberMapper.IsKey)
                {
                    if (whereSetters.Count > 0)
                    {
                        valueSetter = (dbParameters, builder, updateObj, suffix) =>
                        {
                            var fieldValue = valueGetter.Invoke(updateObj);
                            builder.Append(" AND ");
                            var parameterName = $"{this.ormProvider.ParameterPrefix}{memberMapper.MemberName}{suffix}";
                            builder.Append($"{this.ormProvider.GetFieldName(memberMapper.FieldName)}={parameterName}");
                            dbParameters.Add(this.ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue));
                        };
                    }
                    else
                    {
                        valueSetter = (dbParameters, builder, updateObj, suffix) =>
                        {
                            var fieldValue = valueGetter.Invoke(updateObj);
                            var parameterName = $"{this.ormProvider.ParameterPrefix}{memberMapper.MemberName}{suffix}";
                            builder.Append($"{this.ormProvider.GetFieldName(memberMapper.FieldName)}={parameterName}");
                            dbParameters.Add(this.ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue));
                        };
                    }
                    whereSetters.Add(valueSetter);
                }
                else
                {
                    if (valueSetters.Count > 0)
                    {
                        valueSetter = (dbParameters, builder, updateObj, suffix) =>
                        {
                            var fieldValue = valueGetter.Invoke(updateObj);
                            builder.Append(',');
                            var parameterName = $"{this.ormProvider.ParameterPrefix}{memberMapper.MemberName}{suffix}";
                            builder.Append($"{this.ormProvider.GetFieldName(memberMapper.FieldName)}={parameterName}");
                            dbParameters.Add(this.ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue));
                        };
                    }
                    else
                    {
                        valueSetter = (dbParameters, builder, updateObj, suffix) =>
                        {
                            var fieldValue = valueGetter.Invoke(updateObj);
                            var parameterName = $"{this.ormProvider.ParameterPrefix}{memberMapper.MemberName}{suffix}";
                            builder.Append($"{this.ormProvider.GetFieldName(memberMapper.FieldName)}={parameterName}");
                            dbParameters.Add(this.ormProvider.CreateParameter(parameterName, memberMapper.NativeDbType, fieldValue));
                        };
                    }
                    valueSetters.Add(valueSetter);
                }
            }
            commandInitializer = (dbParameters, builder, dbContext, updateObj, suffix) =>
            {
                var dictObj = updateObj as IDictionary<string, object>;
                builder.Append($"UPDATE {this.ormProvider.GetTableName(entityMapper.TableName)} SET ");
                foreach (var valueSetter in valueSetters)
                    valueSetter.Invoke(dbParameters, builder, dictObj, suffix);
                builder.Append(" WHERE ");
                foreach (var valueSetter in whereSetters)
                    valueSetter.Invoke(dbParameters, builder, dictObj, suffix);
            };
        }
        else
        {
            var typedCommandInitializer = RepositoryHelper.BuildTypedBulkCommandInitializer(this.DbContext, entityType, updateObjType, 2, null, null)
                as Action<IDataParameterCollection, StringBuilder, DbContext, string, string, object, string>;
            var entityMapper = this.entityMapProvider.GetEntityMap(entityType);
            var headSql = $"UPDATE {this.ormProvider.GetTableName(entityMapper.TableName)} SET ";
            commandInitializer = (dbParameters, builder, dbContext, updateObj, suffix)
                => typedCommandInitializer.Invoke(dbParameters, builder, dbContext, headSql, ";", updateObj, suffix);
        }
        return (isNeedClose, connection, command, commandInitializer);
    }
    public int UpdateBulk<TEntity>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, IEnumerable updateObjs,
        int bulkCount, Action<IDataParameterCollection, StringBuilder, DbContext, object, string> commandInitializer)
    {
        int index = 0, result = 0;
        var builder = new StringBuilder();

        connection.Open();
        foreach (var updateObj in updateObjs)
        {
            if (index > 0) builder.Append(';');
            commandInitializer.Invoke(command.Parameters, builder, this.DbContext, updateObj, index.ToString());
            index++;

            if (index >= bulkCount)
            {
                command.CommandText = builder.ToString();
                this.Initialize(command);

                result += command.ExecuteNonQuery();
                builder.Clear();
                command.Parameters.Clear();
                index = 0;
            }
        }
        if (index > 0)
        {
            command.CommandText = builder.ToString();
            this.Initialize(command);

            result += command.ExecuteNonQuery();
            builder.Clear();
            command.Parameters.Clear();
        }

        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        return result;
    }
    public async Task<int> UpdateBulkAsync<TEntity>(bool isNeedClose, ITheaConnection connection, ITheaCommand command, IEnumerable updateObjs,
        int bulkCount, Action<IDataParameterCollection, StringBuilder, DbContext, object, string> commandInitializer, CancellationToken cancellationToken = default)
    {
        int index = 0, result = 0;
        var builder = new StringBuilder();

        await connection.OpenAsync(cancellationToken);
        foreach (var updateObj in updateObjs)
        {
            commandInitializer.Invoke(command.Parameters, builder, this.DbContext, updateObj, index.ToString());
            index++;

            if (index >= bulkCount)
            {
                command.CommandText = builder.ToString();
                this.Initialize(command);

                result += await command.ExecuteNonQueryAsync(cancellationToken);
                builder.Clear();
                command.Parameters.Clear();
                index = 0;
            }
        }
        if (index > 0)
        {
            command.CommandText = builder.ToString();
            this.Initialize(command);

            result += await command.ExecuteNonQueryAsync(cancellationToken);
            builder.Clear();
            command.Parameters.Clear();
        }

        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        return result;
    }
    #endregion

    #region CreateDeleteCommand
    public (bool, ITheaConnection, ITheaCommand) CreateDeleteCommand(Type entityType, object whereObjs, bool isUseKey, bool isBulk)
    {
        if (whereObjs == null)
            throw new ArgumentNullException(nameof(whereObjs));
        (var isNeedClose, var connection, var command) = this.UseMasterCommand();
        var commandInitializer = RepositoryHelper.BuildWhereCommandInitializer(this.DbContext, entityType, whereObjs, 3, isUseKey, false, isBulk);
        command.CommandText = commandInitializer.Invoke(command.Parameters, this.DbContext, whereObjs);
        return (isNeedClose, connection, command);
    }
    #endregion

    #region CreateExecuteCommand
    public (bool, ITheaConnection, ITheaCommand) CreateExecuteCommand(string rawSql, CommandType commandType)
    {
        if (string.IsNullOrEmpty(rawSql))
            throw new ArgumentNullException(nameof(rawSql));
        (var isNeedClose, var connection, var command) = this.UseMasterCommand();
        command.CommandText = rawSql;
        command.CommandType = commandType;
        return (isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand) CreateExecuteCommand(string rawSql, object parameters, CommandType commandType)
    {
        if (string.IsNullOrEmpty(rawSql))
            throw new ArgumentNullException(nameof(rawSql));
        if (parameters == null)
            throw new ArgumentNullException(nameof(parameters));
        var whereObjType = parameters.GetType();
        if (parameters is List<IDbDataParameter> dbParameters)
            return CreateExecuteCommand(rawSql, dbParameters, commandType);
        if (!whereObjType.IsEntityType(out _))
            throw new NotSupportedException("不支持的参数类型，此方法的parameters参数，支持实体类型参数，命名、匿名对象或是字典对象");

        (var isNeedClose, var connection, var command) = this.UseMasterCommand();
        var commandInitializer = RepositoryHelper.BuildRawSqlCommandInitializer(this.ormProvider, rawSql, parameters);
        commandInitializer.Invoke(command.Parameters, this.ormProvider, parameters);
        command.CommandText = rawSql;
        command.CommandType = commandType;
        return (isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand) CreateExecuteCommand(string rawSql, List<IDbDataParameter> parameters, CommandType commandType)
    {
        if (string.IsNullOrEmpty(rawSql))
            throw new ArgumentNullException(nameof(rawSql));
        if (parameters == null || parameters.Count == 0)
            throw new ArgumentNullException(nameof(parameters));
        (var isNeedClose, var connection, var command) = this.UseMasterCommand();
        command.CommandText = rawSql;
        command.CommandType = commandType;
        parameters.ForEach(f => command.Parameters.Add(f));
        return (isNeedClose, connection, command);
    }
    public (bool, ITheaConnection, ITheaCommand, ReusableList<ReaderField>) CreateExecuteCommand(ICommandVisitor visitor)
    {
        (var isNeedClose, var connection, var command) = this.UseMasterCommand(visitor.Command);
        command.CommandText = visitor.BuildSql(out var readerFields);
        return (isNeedClose, connection, command, readerFields);
    }
    #endregion

    #region Execute
    public int Execute(bool isNeedClose, ITheaConnection connection, ITheaCommand command)
    {
        this.Initialize(command);
        connection.Open();
        var result = command.ExecuteNonQuery();
        command.Dispose();
        if (isNeedClose)
        {
            connection.Close();
            this.Dispose();
        }
        return result;
    }
    public async Task<int> ExecuteAsync(bool isNeedClose, ITheaConnection connection, ITheaCommand command, CancellationToken cancellationToken = default)
    {
        this.Initialize(command);
        await connection.OpenAsync(cancellationToken);
        var result = await command.ExecuteNonQueryAsync(cancellationToken);
        await command.DisposeAsync();
        if (isNeedClose)
        {
            await connection.CloseAsync();
            this.Dispose();
        }
        return result;
    }
    #endregion

    #region GetShardingTable
    public string GetShardingTable(TableUsageMode usageMode, Type entityType, params object[] fieldValues)
    {
        if (fieldValues == null || fieldValues.Length == 0)
            throw new ArgumentNullException(nameof(fieldValues), "参数fieldValues不能为null或是空元素");
        if (this.tableShardingProvider == null || !this.tableShardingProvider.TryGetTableSharding(entityType, out var shardingTableInfo))
            throw new InvalidOperationException($"实体表{entityType.FullName}没有配置分表，无需调用此方法");
        if (!this.entityMapProvider.TryGetEntityMap(entityType, out var entityMap))
            throw new InvalidOperationException($"实体表{entityType.FullName}没有配置映射关系，无法获取分表信息");
        return shardingTableInfo.Rules[usageMode].Rule.Invoke(entityMap.TableName, fieldValues);
    }
    #endregion

    #region Others
    public void Close() => this.connection.Close();
    public async Task CloseAsync() => await this.connection.CloseAsync();
    public void BeginTransaction()
    {
        if (this.transaction != null)
            throw new Exception("上一个事务还没有完成，无法开启新事务");
        this.DbContext.Connection ??= this.CreateConnection(this.database.Select());
        this.connection.Open();
        this.DbContext.Transaction = this.connection.BeginTransaction();
        this.transaction.Interceptor = this.interceptor;
    }
    public async Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (this.transaction != null)
            throw new Exception("上一个事务还没有完成，无法开启新事务");
        this.DbContext.Connection ??= this.CreateConnection(this.database.Select());
        await this.connection.OpenAsync(cancellationToken);
        this.DbContext.Transaction = await this.connection.BeginTransactionAsync(cancellationToken);
        this.transaction.Interceptor = this.interceptor;
    }
    public void Commit()
    {
        if (this.transaction == null)
            throw new Exception("还没有开启事务，无法完成提交");
        this.transaction.Commit();
        this.connection.Close();
        this.Dispose();
        this.DbContext.Transaction = null;
        this.DbContext.Connection = null;
    }
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        if (this.transaction == null)
            throw new Exception("还没有开启事务，无法完成提交");
        await this.transaction.CommitAsync(cancellationToken);
        await this.connection.CloseAsync();
        this.DbContext.Transaction = null;
        this.DbContext.Connection = null;
        this.Dispose();
    }
    public void Rollback()
    {
        if (this.transaction == null)
            throw new Exception("还没有开启事务，无法完成回滚");
        this.transaction.Rollback();
        this.connection.Close();
        this.DbContext.Transaction = null;
        this.DbContext.Connection = null;
        this.Dispose();
    }
    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (this.transaction == null)
            throw new Exception("还没有开启事务，无法完成回滚");
        await this.transaction.RollbackAsync(cancellationToken);
        await this.connection.CloseAsync();
        this.DbContext.Transaction = null;
        this.DbContext.Connection = null;
        this.Dispose();
    }
    #endregion
    protected void Initialize(ITheaCommand command)
    {
        if (!string.IsNullOrEmpty(this.HeadRawSql))
            command.CommandText = this.HeadRawSql + command.CommandText;
        if (!string.IsNullOrEmpty(this.TailRawSql))
            command.CommandText += this.TailRawSql;
        if (this.interceptor != null)
            command = this.interceptor.CommandInitialized(command);
    }
    protected void Initialize(ITheaCommand command, string rawSql)
    {
        if (!string.IsNullOrEmpty(this.HeadRawSql))
            rawSql = this.HeadRawSql + rawSql;
        if (!string.IsNullOrEmpty(this.TailRawSql))
            rawSql += this.TailRawSql;
        command.CommandText = rawSql;
        if (this.interceptor != null)
            command = this.interceptor.CommandInitialized(command);
    }
    protected void Initialize(ITheaCommand command, IQueryVisitor visitor, string rawSql)
    {
        command.CommandText = rawSql;
        command.Parameters.Clear();
        if (visitor.NextDbParameters != null && visitor.NextDbParameters.Count > 0)
            visitor.NextDbParameters.CopyTo(command.Parameters);
        if (this.interceptor != null)
            command = this.interceptor.CommandInitialized(command);
    }
    public virtual void Dispose()
    {
        this.HeadRawSql = null;
        this.TailRawSql = null;
    }
}