using Application.Activities;
using Domain.Entities;
using Npgsql;

namespace Infrastructure.Activities;

public sealed class ActivitiesPostgresDataProvider(NpgsqlDataSource dataSource) : IActivityRepository
{
    private const string Columns = "id, name, category_id, date, start_time, end_time, is_completed";

    public async Task<Activity> CreateActivityAsync(Activity activity, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(activity);
        var result = await QueryAsync(
            $"""
            INSERT INTO activity ({Columns})
            VALUES (@id, @name, @category_id, @date, @start_time, @end_time, @is_completed)
            RETURNING {Columns}
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("id", activity.Id);
                cmd.Parameters.AddWithValue("name", activity.Name);
                cmd.Parameters.AddWithValue("category_id", (object?)activity.CategoryId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("date", activity.Date);
                cmd.Parameters.AddWithValue("start_time", activity.StartTime);
                cmd.Parameters.AddWithValue("end_time", activity.EndTime);
                cmd.Parameters.AddWithValue("is_completed", activity.IsCompleted);
            },
            ct);
        return result.Single();
    }

    public async Task<IEnumerable<Activity>> GetActivitiesAsync(CancellationToken ct)
    {
        return await QueryAsync(
            $"SELECT {Columns} FROM activity ORDER BY date, start_time, id",
            _ => { },
            ct);
    }

    public async Task<IEnumerable<Activity>> GetActivitiesInRangeAsync(
        DateOnly startDate, DateOnly endDate, CancellationToken ct)
    {
        return await QueryAsync(
            $"""
            SELECT {Columns} FROM activity
            WHERE date >= @start AND date <= @end
            ORDER BY date, start_time, id
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("start", startDate);
                cmd.Parameters.AddWithValue("end", endDate);
            },
            ct);
    }

    public async Task<Activity> GetActivityByIdAsync(Guid id, CancellationToken ct)
    {
        var result = await QueryAsync(
            $"SELECT {Columns} FROM activity WHERE id = @id",
            cmd => cmd.Parameters.AddWithValue("id", id),
            ct);
        return result.FirstOrDefault() ?? throw NotFound(id);
    }

    public async Task<Activity> UpdateActivityAsync(Guid id, ActivityDataToUpdate data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);
        var result = await QueryAsync(
            $"""
            UPDATE activity SET
                name = COALESCE(@name, name),
                date = COALESCE(@date, date),
                start_time = COALESCE(@start_time, start_time),
                end_time = COALESCE(@end_time, end_time),
                category_id = COALESCE(@category_id, category_id),
                is_completed = COALESCE(@is_completed, is_completed)
            WHERE id = @id
            RETURNING {Columns}
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("id", id);
                cmd.Parameters.Add(new NpgsqlParameter<string?>("name", NpgsqlTypes.NpgsqlDbType.Text) { TypedValue = data.Name });
                cmd.Parameters.Add(new NpgsqlParameter<DateOnly?>("date", NpgsqlTypes.NpgsqlDbType.Date) { TypedValue = data.Date });
                cmd.Parameters.Add(new NpgsqlParameter<TimeOnly?>("start_time", NpgsqlTypes.NpgsqlDbType.Time) { TypedValue = data.StartTime });
                cmd.Parameters.Add(new NpgsqlParameter<TimeOnly?>("end_time", NpgsqlTypes.NpgsqlDbType.Time) { TypedValue = data.EndTime });
                cmd.Parameters.Add(new NpgsqlParameter<Guid?>("category_id", NpgsqlTypes.NpgsqlDbType.Uuid) { TypedValue = data.CategoryId });
                cmd.Parameters.Add(new NpgsqlParameter<bool?>("is_completed", NpgsqlTypes.NpgsqlDbType.Boolean) { TypedValue = data.IsCompleted });
            },
            ct);
        return result.FirstOrDefault() ?? throw NotFound(id);
    }

    public async Task DeleteActivityAsync(Guid id, CancellationToken ct)
    {
        var deleted = await ExecuteAsync(
            "DELETE FROM activity WHERE id = @id",
            cmd => cmd.Parameters.AddWithValue("id", id),
            ct);
        if (deleted == 0)
            throw NotFound(id);
    }

    private async Task<List<Activity>> QueryAsync(
        string sql, Action<NpgsqlCommand> bind, CancellationToken ct)
    {
        try
        {
            await using var cmd = dataSource.CreateCommand(sql);
            bind(cmd);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            var activities = new List<Activity>();
            while (await reader.ReadAsync(ct))
            {
                activities.Add(new Activity(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetFieldValue<DateOnly>(3),
                    reader.GetFieldValue<TimeOnly>(4),
                    reader.GetFieldValue<TimeOnly>(5),
                    reader.IsDBNull(2) ? null : reader.GetGuid(2),
                    reader.GetBoolean(6)));
            }
            return activities;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            throw MissingTable(ex);
        }
    }

    private async Task<int> ExecuteAsync(string sql, Action<NpgsqlCommand> bind, CancellationToken ct)
    {
        try
        {
            await using var cmd = dataSource.CreateCommand(sql);
            bind(cmd);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            throw MissingTable(ex);
        }
    }

    private static KeyNotFoundException NotFound(Guid id) => new($"Activity with id {id} not found.");

    private static InvalidOperationException MissingTable(PostgresException ex) =>
        new("The 'activity' table does not exist in the database. Create it before running the API.", ex);
}
