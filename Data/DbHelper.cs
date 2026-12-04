using System.Data;
using Microsoft.Data.SqlClient;

namespace DistroHub.Data;

public class DbHelper
{
    private readonly string _connectionString;

    public DbHelper(IConfiguration config)
    {
        _connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException(
                "Connection string 'DefaultConnection' not found in appsettings.json");
    }

    // Used directly later for transactions (placing orders)
    public SqlConnection CreateConnection() => new SqlConnection(_connectionString);

    // Shortcut for parameters: turns null into DBNull so SQL accepts it
    public static SqlParameter Param(string name, object? value) =>
        new SqlParameter(name, value ?? DBNull.Value);

    private static SqlCommand BuildCommand(SqlConnection conn, string sql,
        SqlParameter[]? parameters, CommandType type)
    {
        var cmd = new SqlCommand(sql, conn) { CommandType = type };
        if (parameters != null) cmd.Parameters.AddRange(parameters);
        return cmd;
    }

    // SELECT -> list of objects (you pass a "map" that turns one row into one object)
    public async Task<List<T>> QueryAsync<T>(string sql, Func<SqlDataReader, T> map,
        SqlParameter[]? parameters = null, CommandType type = CommandType.Text)
    {
        var list = new List<T>();
        await using var conn = CreateConnection();
        await conn.OpenAsync();
        await using var cmd = BuildCommand(conn, sql, parameters, type);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(map(reader));
        return list;
    }

    // SELECT -> first row only (or null if none)
    public async Task<T?> QuerySingleAsync<T>(string sql, Func<SqlDataReader, T> map,
        SqlParameter[]? parameters = null, CommandType type = CommandType.Text)
    {
        var list = await QueryAsync(sql, map, parameters, type);
        return list.FirstOrDefault();
    }

    // INSERT / UPDATE / DELETE -> number of rows affected
    public async Task<int> ExecuteAsync(string sql, SqlParameter[]? parameters = null,
        CommandType type = CommandType.Text)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync();
        await using var cmd = BuildCommand(conn, sql, parameters, type);
        return await cmd.ExecuteNonQueryAsync();
    }

    // Single value, e.g. COUNT(*) or the new Id from INSERT ... OUTPUT INSERTED.Id
    public async Task<T?> ScalarAsync<T>(string sql, SqlParameter[]? parameters = null,
        CommandType type = CommandType.Text)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync();
        await using var cmd = BuildCommand(conn, sql, parameters, type);
        var result = await cmd.ExecuteScalarAsync();
        if (result == null || result == DBNull.Value) return default;
        return (T)Convert.ChangeType(result, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }
}

public static class ReaderExtensions
{
    // Reads a column by name; returns null/0/false if the DB value is NULL
    public static T Get<T>(this SqlDataReader reader, string column)
    {
        var value = reader[column];
        if (value == DBNull.Value) return default!;
        return (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }
}